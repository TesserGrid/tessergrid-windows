using TesserGrid.Core.Models;

namespace TesserGrid.Core.Geometry;

public static class FrameCalculator
{
    public static GridRect UsableBounds(GridLayout layout, GridRect container)
    {
        var std = container.Standardized();
        var margin = Math.Min(layout.OuterMargin, Math.Min(std.Width, std.Height) * 0.45);
        return new GridRect(
            std.MinX + margin,
            std.MinY + margin,
            Math.Max(1.0, std.Width - 2.0 * margin),
            Math.Max(1.0, std.Height - 2.0 * margin));
    }

    public static GridRect RectForSpan(CellSpan span, GridLayout layout, GridRect container)
    {
        var usable = UsableBounds(layout, container);
        var clamped = layout.ClampSpan(span);
        var colEdges = layout.ColumnEdges;
        var rowEdges = layout.RowEdges;
        var colCount = layout.ColumnCount;
        var rowCount = layout.RowCount;

        var rawLeft = usable.MinX + colEdges[clamped.ColStart] * usable.Width;
        var rawRight = usable.MinX + colEdges[clamped.ColEnd + 1] * usable.Width;
        var rawTop = usable.MinY + rowEdges[clamped.RowStart] * usable.Height;
        var rawBottom = usable.MinY + rowEdges[clamped.RowEnd + 1] * usable.Height;

        var halfGap = layout.CellGap / 2.0;
        var leftInset = clamped.ColStart > 0 ? halfGap : 0.0;
        var rightInset = clamped.ColEnd < colCount - 1 ? halfGap : 0.0;
        var topInset = clamped.RowStart > 0 ? halfGap : 0.0;
        var bottomInset = clamped.RowEnd < rowCount - 1 ? halfGap : 0.0;

        var x = Math.Round(rawLeft + leftInset);
        var y = Math.Round(rawTop + topInset);
        var right = Math.Round(rawRight - rightInset);
        var bottom = Math.Round(rawBottom - bottomInset);
        return new GridRect(x, y, Math.Max(1.0, right - x), Math.Max(1.0, bottom - y));
    }

    public static double[] DividerPositions(TrackAxis axis, GridLayout layout, GridRect container)
    {
        var usable = UsableBounds(layout, container);
        var dividers = layout.DividersForAxis(axis);
        var result = new double[dividers.Count];
        for (var i = 0; i < dividers.Count; i++)
        {
            result[i] = axis == TrackAxis.Column
                ? usable.MinX + dividers[i] * usable.Width
                : usable.MinY + dividers[i] * usable.Height;
        }
        return result;
    }

    public static double NormalizedFraction(
        double coordinate,
        TrackAxis axis,
        GridLayout layout,
        GridRect container)
    {
        if (double.IsNaN(coordinate)) return 0.5;
        if (double.IsPositiveInfinity(coordinate)) return 1.0;
        if (double.IsNegativeInfinity(coordinate)) return 0.0;
        var usable = UsableBounds(layout, container);
        if (axis == TrackAxis.Column)
        {
            return usable.Width > 0 ? Math.Clamp((coordinate - usable.MinX) / usable.Width, 0.0, 1.0) : 0.5;
        }
        return usable.Height > 0 ? Math.Clamp((coordinate - usable.MinY) / usable.Height, 0.0, 1.0) : 0.5;
    }

    public static double NormalizedMosaicRatio(double coordinate, ResolvedMosaicDivider divider)
    {
        if (double.IsNaN(coordinate)) return 0.5;
        if (double.IsPositiveInfinity(coordinate)) return 1.0;
        if (double.IsNegativeInfinity(coordinate)) return 0.0;
        if (divider.Axis == TrackAxis.Column)
        {
            return divider.Bounds.Width > 0
                ? Math.Clamp((coordinate - divider.Bounds.MinX) / divider.Bounds.Width, 0.0, 1.0)
                : 0.5;
        }
        return divider.Bounds.Height > 0
            ? Math.Clamp((coordinate - divider.Bounds.MinY) / divider.Bounds.Height, 0.0, 1.0)
            : 0.5;
    }

    public static (List<ResolvedTile> Tiles, List<ResolvedMosaicDivider> Dividers) MosaicGeometry(
        GridLayout layout,
        GridRect container)
    {
        var tiles = new List<ResolvedTile>();
        var dividers = new List<ResolvedMosaicDivider>();

        if (layout.MosaicRoot is null)
        {
            var idx = 1;
            for (var r = 0; r < layout.RowCount; r++)
            {
                for (var c = 0; c < layout.ColumnCount; c++)
                {
                    var span = CellSpan.Single(r, c);
                    tiles.Add(new ResolvedTile(
                        $"r{r}c{c}",
                        idx++,
                        RectForSpan(span, layout, container),
                        span,
                        null));
                }
            }
            return (tiles, dividers);
        }

        var usable = UsableBounds(layout, container);
        var halfGap = layout.CellGap / 2.0;

        void Traverse(
            SplitNode node,
            GridRect rawRect,
            bool insetLeft,
            bool insetRight,
            bool insetTop,
            bool insetBottom)
        {
            if (node is SplitNode.Leaf leaf)
            {
                var x1 = Math.Round(rawRect.MinX + (insetLeft ? halfGap : 0.0));
                var y1 = Math.Round(rawRect.MinY + (insetTop ? halfGap : 0.0));
                var x2 = Math.Round(rawRect.MaxX - (insetRight ? halfGap : 0.0));
                var y2 = Math.Round(rawRect.MaxY - (insetBottom ? halfGap : 0.0));
                var rect = new GridRect(x1, y1, Math.Max(1.0, x2 - x1), Math.Max(1.0, y2 - y1));
                tiles.Add(new ResolvedTile(leaf.Id, tiles.Count + 1, rect, null, leaf.Id));
                return;
            }

            if (node is SplitNode.Split split)
            {
                var ratio = Math.Clamp(split.Ratio, 0.05, 0.95);
                var firstPct = (int)Math.Round(ratio * 100);
                var secondPct = 100 - firstPct;

                if (split.Axis == TrackAxis.Column)
                {
                    var splitX = rawRect.MinX + rawRect.Width * ratio;
                    dividers.Add(new ResolvedMosaicDivider(
                        split.Id,
                        TrackAxis.Column,
                        splitX,
                        rawRect,
                        ratio,
                        firstPct,
                        secondPct));
                    var firstRect = new GridRect(rawRect.MinX, rawRect.MinY, splitX - rawRect.MinX, rawRect.Height);
                    var secondRect = new GridRect(splitX, rawRect.MinY, rawRect.MaxX - splitX, rawRect.Height);
                    Traverse(split.First, firstRect, insetLeft, true, insetTop, insetBottom);
                    Traverse(split.Second, secondRect, true, insetRight, insetTop, insetBottom);
                }
                else
                {
                    var splitY = rawRect.MinY + rawRect.Height * ratio;
                    dividers.Add(new ResolvedMosaicDivider(
                        split.Id,
                        TrackAxis.Row,
                        splitY,
                        rawRect,
                        ratio,
                        firstPct,
                        secondPct));
                    var firstRect = new GridRect(rawRect.MinX, rawRect.MinY, rawRect.Width, splitY - rawRect.MinY);
                    var secondRect = new GridRect(rawRect.MinX, splitY, rawRect.Width, rawRect.MaxY - splitY);
                    Traverse(split.First, firstRect, insetLeft, insetRight, insetTop, true);
                    Traverse(split.Second, secondRect, insetLeft, insetRight, true, insetBottom);
                }
            }
        }

        Traverse(layout.MosaicRoot, usable, false, false, false, false);
        return (tiles, dividers);
    }

    public static List<ResolvedTile> ResolveTiles(GridLayout layout, GridRect container) =>
        MosaicGeometry(layout, container).Tiles;

    public static GridRect RectForTarget(SnapTarget target, GridLayout layout, GridRect container)
    {
        var clamped = layout.ClampTarget(target);
        if (clamped is SnapTarget.Regular r)
        {
            return RectForSpan(r.Span, layout, container);
        }

        var mosaic = (SnapTarget.Mosaic)clamped;
        var tiles = ResolveTiles(layout, container);
        var set = new HashSet<string>(mosaic.LeafIds, StringComparer.Ordinal);
        GridRect? union = null;
        foreach (var tile in tiles)
        {
            if (tile.LeafId is not null && set.Contains(tile.LeafId))
            {
                union = union.HasValue ? union.Value.Union(tile.Rect) : tile.Rect;
            }
        }
        return union ?? UsableBounds(layout, container);
    }

    public static SnapTarget UnionTarget(
        SnapTarget a,
        SnapTarget b,
        GridLayout layout,
        GridRect container)
    {
        if (!layout.IsMosaic && a is SnapTarget.Regular ra && b is SnapTarget.Regular rb)
        {
            return SnapTarget.FromRegular(layout.ClampSpan(ra.Span.Union(rb.Span)));
        }

        var rectA = RectForTarget(a, layout, container);
        var rectB = RectForTarget(b, layout, container);
        var box = rectA.Union(rectB);
        var tiles = ResolveTiles(layout, container);
        var coveredIds = new List<string>();
        foreach (var tile in tiles)
        {
            if (tile.LeafId is null) continue;
            var inter = box.Intersect(tile.Rect);
            if (inter.HasValue && inter.Value.Area >= tile.Rect.Area * 0.25)
            {
                coveredIds.Add(tile.LeafId);
            }
        }
        return coveredIds.Count > 0 ? SnapTarget.FromMosaic(coveredIds) : layout.ClampTarget(a);
    }

    public static SnapTarget NearestTarget(GridRect frame, GridLayout layout, GridRect container)
    {
        var std = frame.Standardized();
        var tiles = ResolveTiles(layout, container);
        if (tiles.Count == 0) return layout.FullGridTarget;

        if (!layout.IsMosaic)
        {
            int minRow = int.MaxValue, maxRow = -1, minCol = int.MaxValue, maxCol = -1;
            ResolvedTile? bestTile = null;
            var bestOverlap = -1.0;

            foreach (var tile in tiles)
            {
                if (tile.CellSpan is not { } s) continue;
                var inter = std.Intersect(tile.Rect);
                var overlap = inter?.Area ?? 0.0;
                if (overlap > bestOverlap)
                {
                    bestOverlap = overlap;
                    bestTile = tile;
                }
                if (tile.Rect.Area > 0 && overlap >= tile.Rect.Area * 0.35)
                {
                    minRow = Math.Min(minRow, s.RowStart);
                    maxRow = Math.Max(maxRow, s.RowEnd);
                    minCol = Math.Min(minCol, s.ColStart);
                    maxCol = Math.Max(maxCol, s.ColEnd);
                }
            }

            if (maxRow >= minRow && maxCol >= minCol)
            {
                return SnapTarget.FromRegular(new CellSpan(minRow, maxRow, minCol, maxCol));
            }
            if (bestTile?.CellSpan is { } fallback && bestOverlap > 0)
            {
                return SnapTarget.FromRegular(fallback);
            }

            var center = new GridPoint(std.MidX, std.MidY);
            var closest = tiles.OrderBy(t => DistanceSq(center, new GridPoint(t.Rect.MidX, t.Rect.MidY))).First();
            return SnapTarget.FromTile(closest);
        }

        // Dynamic mosaic: include all leaf tiles with >=35% overlap, else largest overlap / nearest center
        var matched = new List<string>();
        ResolvedTile? bestMosaicTile = null;
        var bestMosaicOverlap = -1.0;

        foreach (var tile in tiles)
        {
            if (tile.LeafId is null) continue;
            var inter = std.Intersect(tile.Rect);
            var overlap = inter?.Area ?? 0.0;
            if (overlap > bestMosaicOverlap)
            {
                bestMosaicOverlap = overlap;
                bestMosaicTile = tile;
            }
            if (tile.Rect.Area > 0 && overlap >= tile.Rect.Area * 0.35)
            {
                matched.Add(tile.LeafId);
            }
        }

        if (matched.Count > 0) return SnapTarget.FromMosaic(matched);
        if (bestMosaicTile?.LeafId is not null && bestMosaicOverlap > 0)
        {
            return SnapTarget.FromMosaic([bestMosaicTile.LeafId]);
        }

        var pt = new GridPoint(std.MidX, std.MidY);
        var nearest = tiles.OrderBy(t => DistanceSq(pt, new GridPoint(t.Rect.MidX, t.Rect.MidY))).First();
        return SnapTarget.FromTile(nearest);
    }

    public static SnapTarget MovedTarget(
        SnapTarget current,
        GridDirection direction,
        GridLayout layout,
        GridRect container)
    {
        var clamped = layout.ClampTarget(current);
        if (!layout.IsMosaic && clamped is SnapTarget.Regular reg)
        {
            return SnapTarget.FromRegular(reg.Span.Move(direction, layout.RowCount, layout.ColumnCount));
        }

        var currentRect = RectForTarget(clamped, layout, container);
        var tiles = ResolveTiles(layout, container);
        var currentSet = clamped is SnapTarget.Mosaic m
            ? new HashSet<string>(m.LeafIds, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        var neighbor = FindNeighborTile(currentRect, tiles, currentSet, direction);
        return neighbor?.LeafId is not null ? SnapTarget.FromMosaic([neighbor.LeafId]) : clamped;
    }

    public static SnapTarget ExpandedTarget(
        SnapTarget current,
        GridDirection direction,
        GridLayout layout,
        GridRect container)
    {
        var clamped = layout.ClampTarget(current);
        if (!layout.IsMosaic && clamped is SnapTarget.Regular reg)
        {
            return SnapTarget.FromRegular(reg.Span.Expand(direction, layout.RowCount, layout.ColumnCount));
        }

        var currentRect = RectForTarget(clamped, layout, container);
        var tiles = ResolveTiles(layout, container);
        var currentSet = clamped is SnapTarget.Mosaic m
            ? new HashSet<string>(m.LeafIds, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        var neighbor = FindNeighborTile(currentRect, tiles, currentSet, direction);
        if (neighbor?.LeafId is null) return clamped;
        return UnionTarget(clamped, SnapTarget.FromMosaic([neighbor.LeafId]), layout, container);
    }

    public static SnapTarget ShrunkTarget(
        SnapTarget current,
        GridDirection direction,
        GridLayout layout,
        GridRect container)
    {
        var clamped = layout.ClampTarget(current);
        if (!layout.IsMosaic && clamped is SnapTarget.Regular reg)
        {
            return SnapTarget.FromRegular(reg.Span.Shrink(direction, layout.RowCount, layout.ColumnCount));
        }

        if (clamped is not SnapTarget.Mosaic mosaic || mosaic.LeafIds.Count <= 1) return clamped;

        var tiles = ResolveTiles(layout, container)
            .Where(t => t.LeafId is not null && mosaic.LeafIds.Contains(t.LeafId, StringComparer.Ordinal))
            .ToList();
        if (tiles.Count <= 1) return clamped;

        // Drop the tile(s) at the edge being shrunk from
        const double tol = 6.0;
        List<ResolvedTile> remaining = direction switch
        {
            GridDirection.Left => tiles.Where(t => t.Rect.MaxX < tiles.Max(x => x.Rect.MaxX) - tol).ToList(),
            GridDirection.Right => tiles.Where(t => t.Rect.MinX > tiles.Min(x => x.Rect.MinX) + tol).ToList(),
            GridDirection.Up => tiles.Where(t => t.Rect.MaxY < tiles.Max(x => x.Rect.MaxY) - tol).ToList(),
            GridDirection.Down => tiles.Where(t => t.Rect.MinY > tiles.Min(x => x.Rect.MinY) + tol).ToList(),
            _ => tiles,
        };

        if (remaining.Count == 0)
        {
            // Keep single tile furthest in the kept direction
            var kept = direction switch
            {
                GridDirection.Left => tiles.OrderBy(t => t.Rect.MinX).First(),
                GridDirection.Right => tiles.OrderByDescending(t => t.Rect.MaxX).First(),
                GridDirection.Up => tiles.OrderBy(t => t.Rect.MinY).First(),
                _ => tiles.OrderByDescending(t => t.Rect.MaxY).First(),
            };
            return SnapTarget.FromMosaic([kept.LeafId!]);
        }

        return SnapTarget.FromMosaic(remaining.Select(t => t.LeafId!));
    }

    private static ResolvedTile? FindNeighborTile(
        GridRect origin,
        IReadOnlyList<ResolvedTile> tiles,
        HashSet<string> excludedLeafIds,
        GridDirection direction)
    {
        ResolvedTile? best = null;
        var bestScore = double.PositiveInfinity;

        foreach (var tile in tiles)
        {
            if (tile.LeafId is null || excludedLeafIds.Contains(tile.LeafId)) continue;
            var r = tile.Rect;

            double primaryDist;
            double crossOverlap;
            switch (direction)
            {
                case GridDirection.Left:
                    if (r.MidX >= origin.MidX - 1) continue;
                    primaryDist = Math.Max(0, origin.MinX - r.MaxX);
                    crossOverlap = Math.Min(origin.MaxY, r.MaxY) - Math.Max(origin.MinY, r.MinY);
                    break;
                case GridDirection.Right:
                    if (r.MidX <= origin.MidX + 1) continue;
                    primaryDist = Math.Max(0, r.MinX - origin.MaxX);
                    crossOverlap = Math.Min(origin.MaxY, r.MaxY) - Math.Max(origin.MinY, r.MinY);
                    break;
                case GridDirection.Up:
                    if (r.MidY >= origin.MidY - 1) continue;
                    primaryDist = Math.Max(0, origin.MinY - r.MaxY);
                    crossOverlap = Math.Min(origin.MaxX, r.MaxX) - Math.Max(origin.MinX, r.MinX);
                    break;
                default:
                    if (r.MidY <= origin.MidY + 1) continue;
                    primaryDist = Math.Max(0, r.MinY - origin.MaxY);
                    crossOverlap = Math.Min(origin.MaxX, r.MaxX) - Math.Max(origin.MinX, r.MinX);
                    break;
            }

            if (crossOverlap <= -16.0) continue;
            var score = primaryDist * 4.0 + Math.Abs((direction is GridDirection.Left or GridDirection.Right ? r.MidY - origin.MidY : r.MidX - origin.MidX)) - Math.Max(0, crossOverlap) * 0.25;
            if (score < bestScore)
            {
                bestScore = score;
                best = tile;
            }
        }
        return best;
    }

    /// <summary>
    /// Selects the best neighbor frame index in <paramref name="direction"/> from <paramref name="origin"/>.
    /// Frames are expected in front-to-back Z-order so earlier entries break ties.
    /// Substantially overlapping background windows are deprioritized behind adjacent/separate windows
    /// while tolerating minor edge rounding overlaps (&lt;= 4 px).
    /// </summary>
    public static int? NeighborIndex(
        GridRect origin,
        GridDirection direction,
        IReadOnlyList<GridRect> frames)
    {
        if (frames.Count == 0) return null;

        var originRect = origin.Standardized();
        int? bestIndex = null;
        var bestOverlaps = true;
        var bestScore = double.PositiveInfinity;

        for (var i = 0; i < frames.Count; i++)
        {
            var frame = frames[i].Standardized();
            var inDirection = direction switch
            {
                GridDirection.Left => frame.MidX < originRect.MinX + 2.0,
                GridDirection.Right => frame.MidX > originRect.MaxX - 2.0,
                GridDirection.Up => frame.MidY < originRect.MinY + 2.0,
                _ => frame.MidY > originRect.MaxY - 2.0,
            };
            if (!inDirection) continue;

            var overlaps = SignificantlyOverlaps(originRect, frame);
            var score = DirectionalScore(originRect, frame, direction);

            if (!bestIndex.HasValue)
            {
                bestIndex = i;
                bestOverlaps = overlaps;
                bestScore = score;
                continue;
            }

            if (overlaps != bestOverlaps)
            {
                if (!overlaps)
                {
                    bestIndex = i;
                    bestOverlaps = false;
                    bestScore = score;
                }
                continue;
            }

            // Strict '<' preserves front-to-back tie breaking (earlier index wins equal scores).
            if (score < bestScore)
            {
                bestIndex = i;
                bestOverlaps = overlaps;
                bestScore = score;
            }
        }

        return bestIndex;
    }

    public static bool SignificantlyOverlaps(GridRect a, GridRect b, double tolerance = 4.0)
    {
        var intersection = a.Intersect(b);
        return intersection.HasValue &&
               intersection.Value.Width > tolerance &&
               intersection.Value.Height > tolerance;
    }

    public static double DirectionalScore(GridRect origin, GridRect candidate, GridDirection direction)
    {
        switch (direction)
        {
            case GridDirection.Left:
            {
                var primaryGap = Math.Max(0.0, origin.MinX - candidate.MaxX);
                var overlap = Math.Max(0.0, Math.Min(origin.MaxY, candidate.MaxY) - Math.Max(origin.MinY, candidate.MinY));
                var perpDistance = Math.Abs(origin.MidY - candidate.MidY);
                return primaryGap * 4.0 + (overlap > 0.0 ? perpDistance * 0.25 : perpDistance * 2.0 + 500.0);
            }
            case GridDirection.Right:
            {
                var primaryGap = Math.Max(0.0, candidate.MinX - origin.MaxX);
                var overlap = Math.Max(0.0, Math.Min(origin.MaxY, candidate.MaxY) - Math.Max(origin.MinY, candidate.MinY));
                var perpDistance = Math.Abs(origin.MidY - candidate.MidY);
                return primaryGap * 4.0 + (overlap > 0.0 ? perpDistance * 0.25 : perpDistance * 2.0 + 500.0);
            }
            case GridDirection.Up:
            {
                var primaryGap = Math.Max(0.0, origin.MinY - candidate.MaxY);
                var overlap = Math.Max(0.0, Math.Min(origin.MaxX, candidate.MaxX) - Math.Max(origin.MinX, candidate.MinX));
                var perpDistance = Math.Abs(origin.MidX - candidate.MidX);
                return primaryGap * 4.0 + (overlap > 0.0 ? perpDistance * 0.25 : perpDistance * 2.0 + 500.0);
            }
            default:
            {
                var primaryGap = Math.Max(0.0, candidate.MinY - origin.MaxY);
                var overlap = Math.Max(0.0, Math.Min(origin.MaxX, candidate.MaxX) - Math.Max(origin.MinX, candidate.MinX));
                var perpDistance = Math.Abs(origin.MidX - candidate.MidX);
                return primaryGap * 4.0 + (overlap > 0.0 ? perpDistance * 0.25 : perpDistance * 2.0 + 500.0);
            }
        }
    }

    private static double DistanceSq(GridPoint a, GridPoint b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    // Quick Snap Targets (Halves, Quarters, Direct Tile Index, Center)

    private static readonly string[] QuickSnapKeys =
    [
        "1", "2", "3", "4", "5", "6", "7", "8", "9", "0",
        "A", "B", "C", "D", "E", "F", "G", "H", "I", "J",
        "K", "L", "M", "N", "O", "P", "Q", "R", "S", "T",
        "U", "V", "W", "X", "Y", "Z",
    ];

    public static string? QuickSnapKeyLabel(int oneBasedIndex)
    {
        if (oneBasedIndex < 1 || oneBasedIndex > QuickSnapKeys.Length) return null;
        return QuickSnapKeys[oneBasedIndex - 1];
    }

    public static int? OneBasedTileIndexForQuickSnapKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var norm = key.Trim().ToUpperInvariant();
        var idx = Array.IndexOf(QuickSnapKeys, norm);
        return idx >= 0 ? idx + 1 : null;
    }

    public static SnapTarget? TileTarget(int oneBasedIndex, GridLayout layout, GridRect container)
    {
        if (oneBasedIndex < 1) return null;
        var tiles = ResolveTiles(layout, container);
        if (oneBasedIndex > tiles.Count) return null;
        return SnapTarget.FromTile(tiles[oneBasedIndex - 1]);
    }

    public static SnapTarget HalfTarget(GridDirection edge, GridLayout layout, GridRect container)
    {
        if (!layout.IsMosaic)
        {
            var maxRow = Math.Max(0, layout.RowCount - 1);
            var maxCol = Math.Max(0, layout.ColumnCount - 1);
            var midCol = Math.Max(0, (layout.ColumnCount / 2) - 1);
            var midRow = Math.Max(0, (layout.RowCount / 2) - 1);
            return edge switch
            {
                GridDirection.Left => SnapTarget.FromRegular(new CellSpan(0, maxRow, 0, midCol)),
                GridDirection.Right => SnapTarget.FromRegular(new CellSpan(
                    0,
                    maxRow,
                    layout.ColumnCount >= 2 ? Math.Min(maxCol, midCol + 1) : 0,
                    maxCol)),
                GridDirection.Up => SnapTarget.FromRegular(new CellSpan(0, midRow, 0, maxCol)),
                _ => SnapTarget.FromRegular(new CellSpan(
                    layout.RowCount >= 2 ? Math.Min(maxRow, midRow + 1) : 0,
                    maxRow,
                    0,
                    maxCol)),
            };
        }

        var rect = container.Standardized();
        var halfRect = edge switch
        {
            GridDirection.Left => new GridRect(rect.MinX, rect.MinY, rect.Width / 2.0, rect.Height),
            GridDirection.Right => new GridRect(rect.MidX, rect.MinY, rect.Width / 2.0, rect.Height),
            GridDirection.Up => new GridRect(rect.MinX, rect.MinY, rect.Width, rect.Height / 2.0),
            _ => new GridRect(rect.MinX, rect.MidY, rect.Width, rect.Height / 2.0),
        };
        return NearestTarget(halfRect, layout, rect);
    }

    public static SnapTarget QuarterTarget(
        GridDirection horizontal,
        GridDirection vertical,
        GridLayout layout,
        GridRect container)
    {
        if (!layout.IsMosaic)
        {
            var maxRow = Math.Max(0, layout.RowCount - 1);
            var maxCol = Math.Max(0, layout.ColumnCount - 1);
            var midCol = Math.Max(0, (layout.ColumnCount / 2) - 1);
            var midRow = Math.Max(0, (layout.RowCount / 2) - 1);
            var colStart = horizontal == GridDirection.Right && layout.ColumnCount >= 2
                ? Math.Min(maxCol, midCol + 1)
                : 0;
            var colEnd = horizontal == GridDirection.Right ? maxCol : midCol;
            var rowStart = vertical == GridDirection.Down && layout.RowCount >= 2
                ? Math.Min(maxRow, midRow + 1)
                : 0;
            var rowEnd = vertical == GridDirection.Down ? maxRow : midRow;
            return SnapTarget.FromRegular(new CellSpan(rowStart, rowEnd, colStart, colEnd));
        }

        var rect = container.Standardized();
        var qx = horizontal == GridDirection.Right ? rect.MidX : rect.MinX;
        var qy = vertical == GridDirection.Down ? rect.MidY : rect.MinY;
        var quarterRect = new GridRect(qx, qy, rect.Width / 2.0, rect.Height / 2.0);
        return NearestTarget(quarterRect, layout, rect);
    }

    public static GridRect CenteredRect(
        double windowWidth,
        double windowHeight,
        GridRect container,
        double outerMargin = 0)
    {
        var rect = container.Standardized();
        var safeMargin = double.IsFinite(outerMargin) ? Math.Max(0, outerMargin) : 0;
        var usableWidth = Math.Max(1.0, rect.Width - 2.0 * safeMargin);
        var usableHeight = Math.Max(1.0, rect.Height - 2.0 * safeMargin);
        var width = double.IsFinite(windowWidth) && windowWidth > 0
            ? Math.Min(windowWidth, usableWidth)
            : usableWidth;
        var height = double.IsFinite(windowHeight) && windowHeight > 0
            ? Math.Min(windowHeight, usableHeight)
            : usableHeight;
        var x = Math.Round(rect.MinX + safeMargin + (usableWidth - width) / 2.0, MidpointRounding.AwayFromZero);
        var y = Math.Round(rect.MinY + safeMargin + (usableHeight - height) / 2.0, MidpointRounding.AwayFromZero);
        return new GridRect(
            x,
            y,
            Math.Max(1.0, Math.Round(width, MidpointRounding.AwayFromZero)),
            Math.Max(1.0, Math.Round(height, MidpointRounding.AwayFromZero)));
    }
}
