using TesserGrid.Core.Models;

namespace TesserGrid.Core.Geometry;

public sealed record LinkedResizeResult(
    GridLayout UpdatedLayout,
    int? MovedColumnDivider,
    int? MovedRowDivider,
    IReadOnlyList<string> MovedSplitIds);

public static class LinkedResizeCalculator
{
    private const double MinEdgeDelta = 3.0;
    private const double AnchoredEdgeTolerance = 8.0;

    /// <summary>
    /// Verifies that at least one edge moved while its opposite edge stayed anchored,
    /// preventing window moves or DPI jumps from falsely triggering linked grid resizing.
    /// </summary>
    public static bool IsAnchoredEdgeResize(GridRect initialFrame, GridRect currentFrame)
    {
        var a = initialFrame.Standardized();
        var b = currentFrame.Standardized();

        var dLeft = Math.Abs(b.MinX - a.MinX);
        var dRight = Math.Abs(b.MaxX - a.MaxX);
        var dTop = Math.Abs(b.MinY - a.MinY);
        var dBottom = Math.Abs(b.MaxY - a.MaxY);

        var horizResized =
            (dLeft >= MinEdgeDelta && dRight <= AnchoredEdgeTolerance) ||
            (dRight >= MinEdgeDelta && dLeft <= AnchoredEdgeTolerance);
        var vertResized =
            (dTop >= MinEdgeDelta && dBottom <= AnchoredEdgeTolerance) ||
            (dBottom >= MinEdgeDelta && dTop <= AnchoredEdgeTolerance);

        // If one axis moved as a whole (both edges shifted equally), reject as a window drag
        if (!horizResized && (dLeft > AnchoredEdgeTolerance || dRight > AnchoredEdgeTolerance)) return false;
        if (!vertResized && (dTop > AnchoredEdgeTolerance || dBottom > AnchoredEdgeTolerance)) return false;

        return horizResized || vertResized;
    }

    public static LinkedResizeResult? ApplyTargetResize(
        GridRect initialFrame,
        GridRect currentFrame,
        SnapTarget windowTarget,
        GridLayout baseLayout,
        GridRect container)
    {
        if (!IsAnchoredEdgeResize(initialFrame, currentFrame)) return null;

        var clamped = baseLayout.ClampTarget(windowTarget);
        if (!baseLayout.IsMosaic && clamped is SnapTarget.Regular reg)
        {
            return ApplyRegularResize(initialFrame, currentFrame, reg.Span, baseLayout, container);
        }
        if (baseLayout.IsMosaic && clamped is SnapTarget.Mosaic mos)
        {
            return ApplyMosaicResize(initialFrame, currentFrame, mos, baseLayout, container);
        }
        return null;
    }

    private static LinkedResizeResult? ApplyRegularResize(
        GridRect initialFrame,
        GridRect currentFrame,
        CellSpan span,
        GridLayout baseLayout,
        GridRect container)
    {
        var a = initialFrame.Standardized();
        var b = currentFrame.Standardized();
        var halfGap = baseLayout.CellGap / 2.0;

        var layout = baseLayout;
        int? movedCol = null;
        int? movedRow = null;

        var dLeft = Math.Abs(b.MinX - a.MinX);
        var dRight = Math.Abs(b.MaxX - a.MaxX);
        if (dRight >= MinEdgeDelta && dLeft <= AnchoredEdgeTolerance && span.ColEnd < layout.ColumnCount - 1)
        {
            var divIdx = span.ColEnd;
            var frac = FrameCalculator.NormalizedFraction(b.MaxX + halfGap, TrackAxis.Column, layout, container);
            var moved = layout.MoveDivider(TrackAxis.Column, divIdx, frac);
            if (moved.HasValue)
            {
                layout = moved.Value.Layout;
                movedCol = divIdx;
            }
        }
        else if (dLeft >= MinEdgeDelta && dRight <= AnchoredEdgeTolerance && span.ColStart > 0)
        {
            var divIdx = span.ColStart - 1;
            var frac = FrameCalculator.NormalizedFraction(b.MinX - halfGap, TrackAxis.Column, layout, container);
            var moved = layout.MoveDivider(TrackAxis.Column, divIdx, frac);
            if (moved.HasValue)
            {
                layout = moved.Value.Layout;
                movedCol = divIdx;
            }
        }

        var dTop = Math.Abs(b.MinY - a.MinY);
        var dBottom = Math.Abs(b.MaxY - a.MaxY);
        if (dBottom >= MinEdgeDelta && dTop <= AnchoredEdgeTolerance && span.RowEnd < layout.RowCount - 1)
        {
            var divIdx = span.RowEnd;
            var frac = FrameCalculator.NormalizedFraction(b.MaxY + halfGap, TrackAxis.Row, layout, container);
            var moved = layout.MoveDivider(TrackAxis.Row, divIdx, frac);
            if (moved.HasValue)
            {
                layout = moved.Value.Layout;
                movedRow = divIdx;
            }
        }
        else if (dTop >= MinEdgeDelta && dBottom <= AnchoredEdgeTolerance && span.RowStart > 0)
        {
            var divIdx = span.RowStart - 1;
            var frac = FrameCalculator.NormalizedFraction(b.MinY - halfGap, TrackAxis.Row, layout, container);
            var moved = layout.MoveDivider(TrackAxis.Row, divIdx, frac);
            if (moved.HasValue)
            {
                layout = moved.Value.Layout;
                movedRow = divIdx;
            }
        }

        if (movedCol is null && movedRow is null) return null;
        return new LinkedResizeResult(layout, movedCol, movedRow, []);
    }

    private static LinkedResizeResult? ApplyMosaicResize(
        GridRect initialFrame,
        GridRect currentFrame,
        SnapTarget.Mosaic target,
        GridLayout baseLayout,
        GridRect container)
    {
        var a = initialFrame.Standardized();
        var b = currentFrame.Standardized();
        var halfGap = baseLayout.CellGap / 2.0;
        var (_, dividers) = FrameCalculator.MosaicGeometry(baseLayout, container);
        var targetLeaves = new HashSet<string>(target.LeafIds, StringComparer.OrdinalIgnoreCase);

        var layout = baseLayout;
        var movedIds = new List<string>();
        const double matchTolerance = 14.0;

        void TryEdge(TrackAxis axis, double oldEdgeCoord, double newEdgeCoord)
        {
            ResolvedMosaicDivider? best = null;
            var bestDist = double.PositiveInfinity;
            foreach (var div in dividers)
            {
                if (div.Axis != axis) continue;
                if (baseLayout.MosaicRoot is not null && targetLeaves.Count > 0)
                {
                    var leavesUnderSplit = baseLayout.MosaicRoot.LeafIdsUnderSplit(div.Id);
                    if (!leavesUnderSplit.Overlaps(targetLeaves)) continue;
                }
                var dist = Math.Abs(div.Position - oldEdgeCoord);
                if (dist <= matchTolerance && dist < bestDist)
                {
                    bestDist = dist;
                    best = div;
                }
            }
            if (best is null) return;
            var ratio = FrameCalculator.NormalizedMosaicRatio(newEdgeCoord, best);
            var updated = layout.MoveMosaicDivider(best.Id, ratio);
            if (updated is not null && !GridLayout.LayoutsEqual(updated, layout))
            {
                layout = updated;
                movedIds.Add(best.Id);
            }
        }

        var dLeft = Math.Abs(b.MinX - a.MinX);
        var dRight = Math.Abs(b.MaxX - a.MaxX);
        if (dRight >= MinEdgeDelta && dLeft <= AnchoredEdgeTolerance)
        {
            TryEdge(TrackAxis.Column, a.MaxX + halfGap, b.MaxX + halfGap);
        }
        else if (dLeft >= MinEdgeDelta && dRight <= AnchoredEdgeTolerance)
        {
            TryEdge(TrackAxis.Column, a.MinX - halfGap, b.MinX - halfGap);
        }

        var dTop = Math.Abs(b.MinY - a.MinY);
        var dBottom = Math.Abs(b.MaxY - a.MaxY);
        if (dBottom >= MinEdgeDelta && dTop <= AnchoredEdgeTolerance)
        {
            TryEdge(TrackAxis.Row, a.MaxY + halfGap, b.MaxY + halfGap);
        }
        else if (dTop >= MinEdgeDelta && dBottom <= AnchoredEdgeTolerance)
        {
            TryEdge(TrackAxis.Row, a.MinY - halfGap, b.MinY - halfGap);
        }

        return movedIds.Count > 0 ? new LinkedResizeResult(layout, null, null, movedIds) : null;
    }

    public static bool TargetAffectedByResize(
        SnapTarget target,
        LinkedResizeResult resize,
        GridLayout baseLayout)
    {
        var clamped = baseLayout.ClampTarget(target);
        if (clamped is SnapTarget.Regular reg)
        {
            if (resize.MovedColumnDivider is { } colDiv &&
                (reg.Span.ColStart == colDiv + 1 || reg.Span.ColEnd == colDiv ||
                 (reg.Span.ColStart <= colDiv && reg.Span.ColEnd > colDiv)))
            {
                return true;
            }
            if (resize.MovedRowDivider is { } rowDiv &&
                (reg.Span.RowStart == rowDiv + 1 || reg.Span.RowEnd == rowDiv ||
                 (reg.Span.RowStart <= rowDiv && reg.Span.RowEnd > rowDiv)))
            {
                return true;
            }
            return false;
        }

        if (clamped is SnapTarget.Mosaic mos && baseLayout.MosaicRoot is not null)
        {
            foreach (var splitId in resize.MovedSplitIds)
            {
                var leaves = baseLayout.MosaicRoot.LeafIdsUnderSplit(splitId);
                if (mos.LeafIds.Any(leaves.Contains)) return true;
            }
        }
        return false;
    }
}
