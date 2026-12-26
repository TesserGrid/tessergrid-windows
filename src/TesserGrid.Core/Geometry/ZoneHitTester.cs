using TesserGrid.Core.Models;

namespace TesserGrid.Core.Geometry;

public static class ZoneHitTester
{
    public static SnapTarget? HitTestTarget(
        GridPoint point,
        GridLayout layout,
        GridRect container,
        double dividerSpanThreshold = 24.0,
        bool clampOutside = true)
    {
        var std = container.Standardized();
        if (!clampOutside && !std.Contains(point)) return null;

        var clampedPt = new GridPoint(
            Math.Clamp(point.X, std.MinX, std.MaxX),
            Math.Clamp(point.Y, std.MinY, std.MaxY));

        if (!layout.IsMosaic)
        {
            return HitTestRegular(clampedPt, layout, std, dividerSpanThreshold);
        }
        return HitTestMosaic(clampedPt, layout, std, dividerSpanThreshold);
    }

    private static SnapTarget HitTestRegular(
        GridPoint point,
        GridLayout layout,
        GridRect container,
        double threshold)
    {
        var colDivs = FrameCalculator.DividerPositions(TrackAxis.Column, layout, container);
        var rowDivs = FrameCalculator.DividerPositions(TrackAxis.Row, layout, container);

        var (colStart, colEnd) = ResolveAxisSpan(point.X, colDivs, layout.ColumnCount, threshold);
        var (rowStart, rowEnd) = ResolveAxisSpan(point.Y, rowDivs, layout.RowCount, threshold);
        return SnapTarget.FromRegular(new CellSpan(rowStart, rowEnd, colStart, colEnd));
    }

    private static (int Start, int End) ResolveAxisSpan(
        double coord,
        double[] dividers,
        int trackCount,
        double threshold)
    {
        if (trackCount <= 1 || dividers.Length == 0) return (0, 0);

        if (threshold > 0)
        {
            var nearestIdx = -1;
            var nearestDist = double.PositiveInfinity;
            for (var i = 0; i < dividers.Length; i++)
            {
                var dist = Math.Abs(coord - dividers[i]);
                if (dist <= threshold && dist < nearestDist)
                {
                    nearestDist = dist;
                    nearestIdx = i;
                }
            }
            if (nearestIdx >= 0)
            {
                return (nearestIdx, Math.Min(trackCount - 1, nearestIdx + 1));
            }
        }

        var track = 0;
        for (var i = 0; i < dividers.Length; i++)
        {
            if (coord >= dividers[i]) track = i + 1;
            else break;
        }
        track = Math.Clamp(track, 0, trackCount - 1);
        return (track, track);
    }

    private static SnapTarget? HitTestMosaic(
        GridPoint point,
        GridLayout layout,
        GridRect container,
        double threshold)
    {
        var tiles = FrameCalculator.ResolveTiles(layout, container);
        if (tiles.Count == 0) return null;

        if (threshold > 0)
        {
            var nearIds = new List<string>();
            foreach (var tile in tiles)
            {
                if (tile.LeafId is null) continue;
                var expanded = new GridRect(
                    tile.Rect.X - threshold,
                    tile.Rect.Y - threshold,
                    tile.Rect.Width + 2.0 * threshold,
                    tile.Rect.Height + 2.0 * threshold);
                if (expanded.Contains(point))
                {
                    nearIds.Add(tile.LeafId);
                }
            }
            if (nearIds.Count > 1)
            {
                return SnapTarget.FromMosaic(nearIds);
            }
        }

        foreach (var tile in tiles)
        {
            if (tile.LeafId is not null && tile.Rect.Contains(point))
            {
                return SnapTarget.FromMosaic([tile.LeafId]);
            }
        }

        var nearest = tiles
            .Where(t => t.LeafId is not null)
            .OrderBy(t =>
            {
                var dx = Math.Max(0, Math.Max(t.Rect.MinX - point.X, point.X - t.Rect.MaxX));
                var dy = Math.Max(0, Math.Max(t.Rect.MinY - point.Y, point.Y - t.Rect.MaxY));
                return dx * dx + dy * dy;
            })
            .FirstOrDefault();

        return nearest?.LeafId is not null ? SnapTarget.FromMosaic([nearest.LeafId]) : null;
    }
}
