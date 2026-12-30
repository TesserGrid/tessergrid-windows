using System.Text.Json.Serialization;
using TesserGrid.Core.Geometry;

namespace TesserGrid.Core.Models;

/// <summary>
/// Resolution-independent grid definition supporting both Regular Row × Column grids
/// and Dynamic Mosaic split-tree grids. 100% JSON compatible with macOS & Linux.
/// </summary>
public sealed record GridLayout
{
    public const double DefaultMinTrackFraction = 0.08;
    private const double UniformityTolerance = 1e-4;

    public static readonly IReadOnlySet<string> StarterPresetNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "2 × 4 Default",
        "Focus + Stack",
        "Ultrawide Bento",
        "Dashboard 1 + 3",
        "1 × 2 Halves",
        "1 × 3 Thirds",
        "2 × 3 Six-Up",
    };

    [JsonPropertyName("id")]
    public string Id { get; init; }

    [JsonPropertyName("name")]
    public string Name { get; init; }

    [JsonPropertyName("columnDividers")]
    public IReadOnlyList<double> ColumnDividers { get; init; }

    [JsonPropertyName("rowDividers")]
    public IReadOnlyList<double> RowDividers { get; init; }

    [JsonPropertyName("outerMargin")]
    public double OuterMargin { get; init; }

    [JsonPropertyName("cellGap")]
    public double CellGap { get; init; }

    [JsonPropertyName("minTrackFraction")]
    public double MinTrackFraction { get; init; }

    [JsonPropertyName("mosaicRoot")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SplitNode? MosaicRoot { get; init; }

    [JsonPropertyName("isDefault")]
    public bool IsDefault { get; init; }

    public GridLayout(
        string? id,
        string name,
        IReadOnlyList<double>? columnDividers,
        IReadOnlyList<double>? rowDividers,
        double outerMargin = 8,
        double cellGap = 8,
        double minTrackFraction = DefaultMinTrackFraction,
        SplitNode? mosaicRoot = null,
        bool isDefault = false)
    {
        Id = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString().ToUpperInvariant() : id;
        Name = name;
        OuterMargin = double.IsFinite(outerMargin) ? Math.Max(0, outerMargin) : 8;
        CellGap = double.IsFinite(cellGap) ? Math.Max(0, cellGap) : 8;
        MinTrackFraction = double.IsFinite(minTrackFraction) ? Math.Clamp(minTrackFraction, 0.02, 0.45) : DefaultMinTrackFraction;
        ColumnDividers = SanitizeDividers(columnDividers ?? [], MinTrackFraction);
        RowDividers = SanitizeDividers(rowDividers ?? [], MinTrackFraction);
        MosaicRoot = mosaicRoot?.Sanitize();
        IsDefault = isDefault;
    }

    public static GridLayout Uniform(
        string name,
        int rows,
        int columns,
        double outerMargin = 8,
        double cellGap = 8,
        double minTrackFraction = DefaultMinTrackFraction,
        string? id = null,
        bool isDefault = false)
    {
        var clampedRows = Math.Max(1, rows);
        var clampedCols = Math.Max(1, columns);
        var effectiveMin = Math.Min(minTrackFraction, (1.0 / Math.Max(clampedRows, clampedCols)) * 0.5);
        return new GridLayout(
            id,
            name,
            EqualDividers(clampedCols),
            EqualDividers(clampedRows),
            outerMargin,
            cellGap,
            effectiveMin,
            null,
            isDefault);
    }

    public static GridLayout Mosaic(
        string name,
        SplitNode root,
        double outerMargin = 8,
        double cellGap = 8,
        double minTrackFraction = 0.12,
        string? id = null,
        bool isDefault = false) =>
        new(id, name, [], [], outerMargin, cellGap, minTrackFraction, root, isDefault);

    /// <summary>
    /// Builds a one-shot Dwindle mosaic layout alternating half-splits starting from
    /// <paramref name="bounds"/>'s longer axis, preserving this layout's <see cref="OuterMargin"/>
    /// and <see cref="CellGap"/> without mutating the saved grid.
    /// Returns <c>null</c> when <paramref name="windowCount"/> is out of <c>1..SplitNode.MaxDepth+1</c>
    /// or any resolved tile falls below 80 × 80 px.
    /// </summary>
    public GridLayout? Dwindle(int windowCount, GridRect bounds)
    {
        if (windowCount < 1 || windowCount > SplitNode.MaxDepth + 1) return null;

        var rect = bounds.Standardized();
        var startWithRow = rect.Height > rect.Width;
        var root = SplitNode.CreateLeaf();
        for (var depth = windowCount - 2; depth >= 0; depth--)
        {
            var axis = ((depth % 2 == 0) != startWithRow) ? TrackAxis.Column : TrackAxis.Row;
            root = SplitNode.CreateSplit(axis, 0.5, SplitNode.CreateLeaf(), root);
        }

        var layout = Mosaic("Dwindle", root, outerMargin: OuterMargin, cellGap: CellGap);
        var tiles = FrameCalculator.ResolveTiles(layout, rect);
        if (tiles.Count != windowCount) return null;
        foreach (var tile in tiles)
        {
            if (tile.Rect.Width < 80.0 || tile.Rect.Height < 80.0)
            {
                return null;
            }
        }
        return layout;
    }

    public static GridLayout DefaultTwoByFour(string? id = null) =>
        Uniform("2 × 4 Default", 2, 4, id: id, isDefault: true);

    public static List<GridLayout> StarterPresets() =>
    [
        DefaultTwoByFour(),
        Mosaic("Focus + Stack", SplitNode.FocusAndStack(), isDefault: true),
        Mosaic("Ultrawide Bento", SplitNode.UltrawideBento(), isDefault: true),
        Mosaic("Dashboard 1 + 3", SplitNode.DashboardOnePlusThree(), isDefault: true),
        Uniform("1 × 2 Halves", 1, 2, isDefault: true),
        Uniform("1 × 3 Thirds", 1, 3, isDefault: true),
        Uniform("2 × 3 Six-Up", 2, 3, isDefault: true),
    ];

    public static List<GridLayout> GetDefaultLayouts(IEnumerable<GridLayout> layouts) =>
        layouts.Where(l => l.IsDefault).ToList();

    public static List<GridLayout> GetCustomLayouts(IEnumerable<GridLayout> layouts) =>
        layouts.Where(l => !l.IsDefault).ToList();

    [JsonIgnore] public bool IsMosaic => MosaicRoot is not null;
    [JsonIgnore] public GridKind Kind => IsMosaic ? GridKind.Mosaic : GridKind.Regular;
    [JsonIgnore] public int ColumnCount => ColumnDividers.Count + 1;
    [JsonIgnore] public int RowCount => RowDividers.Count + 1;
    [JsonIgnore] public int TileCount => MosaicRoot?.LeafCount ?? (RowCount * ColumnCount);

    [JsonIgnore]
    public string SummaryLabel => MosaicRoot is not null
        ? (MosaicRoot.LeafCount == 1 ? "1 tile" : $"{MosaicRoot.LeafCount} tiles")
        : $"{RowCount} × {ColumnCount}";

    [JsonIgnore]
    public SnapTarget FullGridTarget => MosaicRoot is not null
        ? SnapTarget.FromMosaic(MosaicRoot.GetLeafIds())
        : SnapTarget.FromRegular(new CellSpan(0, Math.Max(0, RowCount - 1), 0, Math.Max(0, ColumnCount - 1)));

    [JsonIgnore] public double[] ColumnEdges => [0.0, .. ColumnDividers, 1.0];
    [JsonIgnore] public double[] RowEdges => [0.0, .. RowDividers, 1.0];
    [JsonIgnore] public double[] ColumnFractions => TrackFractions(ColumnDividers);
    [JsonIgnore] public double[] RowFractions => TrackFractions(RowDividers);

    public IReadOnlyList<double> DividersForAxis(TrackAxis axis) =>
        axis == TrackAxis.Column ? ColumnDividers : RowDividers;

    public int TrackCountForAxis(TrackAxis axis) =>
        axis == TrackAxis.Column ? ColumnCount : RowCount;

    public bool IsUniform(TrackAxis axis)
    {
        var current = DividersForAxis(axis);
        var expected = EqualDividers(current.Count + 1);
        if (current.Count != expected.Length) return false;
        for (var i = 0; i < current.Count; i++)
        {
            if (Math.Abs(current[i] - expected[i]) > UniformityTolerance) return false;
        }
        return true;
    }

    public GridLayout ConvertedToMosaic()
    {
        if (IsMosaic) return this;
        var root = SplitNode.FromRegularGrid(ColumnDividers, RowDividers);
        return new GridLayout(
            Id,
            Name,
            [],
            [],
            OuterMargin,
            CellGap,
            Math.Max(MinTrackFraction, 0.10),
            root,
            IsDefault);
    }

    // Regular editing (immutable)
    private GridLayout WithDividers(TrackAxis axis, IReadOnlyList<double> dividers) =>
        axis == TrackAxis.Column
            ? this with { ColumnDividers = dividers.ToArray() }
            : this with { RowDividers = dividers.ToArray() };

    public GridLayout? AddTrack(TrackAxis axis)
    {
        if (IsMosaic) return null;
        var count = TrackCountForAxis(axis);
        if (IsUniform(axis))
        {
            var nextFraction = 1.0 / (count + 1);
            if (nextFraction < MinTrackFraction - 1e-9) return null;
            return WithDividers(axis, EqualDividers(count + 1));
        }

        var current = DividersForAxis(axis);
        double[] edges = [0.0, .. current, 1.0];
        var widestIndex = 0;
        var widestSpan = -1.0;
        for (var i = 0; i < edges.Length - 1; i++)
        {
            var span = edges[i + 1] - edges[i];
            if (span > widestSpan)
            {
                widestSpan = span;
                widestIndex = i;
            }
        }
        if (widestSpan < MinTrackFraction * 2.0 - 1e-9) return null;
        var midpoint = (edges[widestIndex] + edges[widestIndex + 1]) / 2.0;
        var updated = current.ToList();
        updated.Insert(widestIndex, midpoint);
        return WithDividers(axis, updated);
    }

    public GridLayout? RemoveDivider(TrackAxis axis, int index)
    {
        if (IsMosaic) return null;
        var current = DividersForAxis(axis).ToList();
        if (index < 0 || index >= current.Count) return null;
        current.RemoveAt(index);
        return WithDividers(axis, current);
    }

    public GridLayout? RemoveTrack(TrackAxis axis)
    {
        if (IsMosaic) return null;
        var count = TrackCountForAxis(axis);
        if (count <= 1) return null;
        if (IsUniform(axis))
        {
            return WithDividers(axis, EqualDividers(count - 1));
        }

        var current = DividersForAxis(axis);
        var fracs = TrackFractions(current);
        var bestIdx = current.Count - 1;
        var smallest = double.PositiveInfinity;
        for (var i = 0; i < current.Count; i++)
        {
            var combined = fracs[i] + fracs[i + 1];
            if (combined < smallest)
            {
                smallest = combined;
                bestIdx = i;
            }
        }
        return RemoveDivider(axis, bestIdx);
    }

    public (GridLayout Layout, double Value)? MoveDivider(
        TrackAxis axis,
        int index,
        double proposedValue,
        double? snapStep = null)
    {
        if (IsMosaic || double.IsNaN(proposedValue)) return null;
        var current = DividersForAxis(axis).ToList();
        if (index < 0 || index >= current.Count) return null;

        var lower = (index == 0 ? 0.0 : current[index - 1]) + MinTrackFraction;
        var upper = (index == current.Count - 1 ? 1.0 : current[index + 1]) - MinTrackFraction;
        var candidate = proposedValue;
        if (double.IsFinite(candidate) && snapStep.HasValue && double.IsFinite(snapStep.Value) && snapStep.Value > 0)
        {
            candidate = Math.Round(candidate / snapStep.Value) * snapStep.Value;
        }
        var clamped = lower <= upper ? Math.Clamp(candidate, lower, upper) : (lower + upper) / 2.0;
        current[index] = clamped;
        return (WithDividers(axis, current), clamped);
    }

    // Mosaic editing (immutable)
    public GridLayout? SplitMosaicTile(string leafId, TrackAxis axis, double ratio = 0.5)
    {
        if (MosaicRoot is null || !MosaicRoot.ContainsLeaf(leafId)) return null;
        return this with { MosaicRoot = MosaicRoot.SplittingLeaf(leafId, axis, ratio) };
    }

    public GridLayout? RemoveMosaicTile(string leafId)
    {
        if (MosaicRoot is null || MosaicRoot.LeafCount <= 1 || !MosaicRoot.ContainsLeaf(leafId)) return null;
        var updated = MosaicRoot.RemovingLeaf(leafId);
        return updated is null ? null : this with { MosaicRoot = updated };
    }

    public GridLayout? MoveMosaicDivider(string splitId, double proposedRatio, double? snapStep = null)
    {
        if (MosaicRoot is null || !MosaicRoot.ContainsSplit(splitId)) return null;
        return this with
        {
            MosaicRoot = MosaicRoot.UpdatingSplitRatio(
                splitId,
                proposedRatio,
                Math.Max(MinTrackFraction, 0.10),
                snapStep),
        };
    }

    public GridLayout Equalize(TrackAxis? axis = null)
    {
        if (MosaicRoot is not null)
        {
            return this with { MosaicRoot = MosaicRoot.Equalized() };
        }
        return axis switch
        {
            TrackAxis.Column => this with { ColumnDividers = EqualDividers(ColumnCount) },
            TrackAxis.Row => this with { RowDividers = EqualDividers(RowCount) },
            _ => this with
            {
                ColumnDividers = EqualDividers(ColumnCount),
                RowDividers = EqualDividers(RowCount),
            },
        };
    }

    public CellSpan ClampSpan(CellSpan span) => span.Clamp(RowCount, ColumnCount);

    public SnapTarget ClampTarget(SnapTarget target)
    {
        if (MosaicRoot is not null)
        {
            var valid = new HashSet<string>(MosaicRoot.GetLeafIds(), StringComparer.Ordinal);
            if (target is SnapTarget.Mosaic m)
            {
                var filtered = m.LeafIds.Where(valid.Contains).ToArray();
                if (filtered.Length > 0) return SnapTarget.FromMosaic(filtered);
            }
            var first = MosaicRoot.GetLeafIds().FirstOrDefault();
            return first is not null ? SnapTarget.FromMosaic([first]) : SnapTarget.FromMosaic([]);
        }
        return target is SnapTarget.Regular r
            ? SnapTarget.FromRegular(ClampSpan(r.Span))
            : SnapTarget.FromRegular(CellSpan.Single(0, 0));
    }

    public static bool LayoutsEqual(GridLayout? a, GridLayout? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        if (!string.Equals(a.Id, b.Id, StringComparison.Ordinal) ||
            !string.Equals(a.Name, b.Name, StringComparison.Ordinal) ||
            a.IsDefault != b.IsDefault ||
            Math.Abs(a.OuterMargin - b.OuterMargin) > 1e-9 ||
            Math.Abs(a.CellGap - b.CellGap) > 1e-9 ||
            Math.Abs(a.MinTrackFraction - b.MinTrackFraction) > 1e-9 ||
            a.ColumnDividers.Count != b.ColumnDividers.Count ||
            a.RowDividers.Count != b.RowDividers.Count)
        {
            return false;
        }
        for (var i = 0; i < a.ColumnDividers.Count; i++)
        {
            if (Math.Abs(a.ColumnDividers[i] - b.ColumnDividers[i]) > 1e-9) return false;
        }
        for (var i = 0; i < a.RowDividers.Count; i++)
        {
            if (Math.Abs(a.RowDividers[i] - b.RowDividers[i]) > 1e-9) return false;
        }
        return SplitNode.StructurallyEqual(a.MosaicRoot, b.MosaicRoot);
    }

    public static double[] EqualDividers(int trackCount)
    {
        if (trackCount <= 1) return [];
        var result = new double[trackCount - 1];
        for (var i = 1; i < trackCount; i++)
        {
            result[i - 1] = (double)i / trackCount;
        }
        return result;
    }

    private static double[] TrackFractions(IReadOnlyList<double> dividers)
    {
        double[] edges = [0.0, .. dividers, 1.0];
        var result = new double[edges.Length - 1];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = edges[i + 1] - edges[i];
        }
        return result;
    }

    public static double[] SanitizeDividers(IEnumerable<double> raw, double minTrackFraction)
    {
        var sorted = raw.Where(v => double.IsFinite(v) && v > 0.0 && v < 1.0).OrderBy(v => v).ToArray();
        var result = new List<double>();
        var previous = 0.0;
        foreach (var value in sorted)
        {
            var minAllowed = previous + minTrackFraction;
            var maxAllowed = 1.0 - minTrackFraction;
            if (minAllowed > maxAllowed + 1e-9) break;
            var adjusted = Math.Clamp(value, minAllowed, maxAllowed);
            if (adjusted - previous >= minTrackFraction - 1e-9 &&
                1.0 - adjusted >= minTrackFraction - 1e-9)
            {
                result.Add(adjusted);
                previous = adjusted;
            }
        }
        return result.ToArray();
    }
}
