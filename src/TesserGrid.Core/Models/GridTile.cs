using TesserGrid.Core.Geometry;

namespace TesserGrid.Core.Models;

public enum GridKind
{
    Regular,
    Mosaic,
}

public sealed record ResolvedTile(
    string Id,
    int DisplayIndex,
    GridRect Rect,
    CellSpan? CellSpan,
    string? LeafId)
{
    public string Label => CellSpan is { } s
        ? $"R{s.RowStart + 1} · C{s.ColStart + 1}"
        : $"Tile {DisplayIndex}";

    public SnapTarget Target => SnapTarget.FromTile(this);
}

public sealed record ResolvedMosaicDivider(
    string Id,
    TrackAxis Axis,
    double Position,
    GridRect Bounds,
    double Ratio,
    int FirstPercent,
    int SecondPercent);

public abstract record SnapTarget
{
    public sealed record Regular(CellSpan Span) : SnapTarget;

    public sealed record Mosaic : SnapTarget, IEquatable<Mosaic>
    {
        public IReadOnlyList<string> LeafIds { get; }

        public Mosaic(IEnumerable<string> leafIds)
        {
            LeafIds = leafIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();
        }

        public bool Equals(Mosaic? other) =>
            other is not null && LeafIds.SequenceEqual(other.LeafIds, StringComparer.Ordinal);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var id in LeafIds) hash.Add(id, StringComparer.Ordinal);
            return hash.ToHashCode();
        }
    }

    public static SnapTarget FromRegular(CellSpan span) => new Regular(span);
    public static SnapTarget FromMosaic(IEnumerable<string> leafIds) => new Mosaic(leafIds);

    public static SnapTarget FromTile(ResolvedTile tile) =>
        tile.LeafId is not null
            ? new Mosaic([tile.LeafId])
            : new Regular(tile.CellSpan ?? CellSpan.Single(0, 0));

    public int TileCount => this switch
    {
        Regular r => r.Span.CellCount,
        Mosaic m => m.LeafIds.Count,
        _ => 0,
    };

    public bool IsSingleTile => TileCount == 1;

    public bool ContainsTile(ResolvedTile tile) => this switch
    {
        Regular r => tile.CellSpan is { } span && r.Span.Contains(span.RowStart, span.ColStart),
        Mosaic m => tile.LeafId is not null && m.LeafIds.Contains(tile.LeafId, StringComparer.Ordinal),
        _ => false,
    };
}
