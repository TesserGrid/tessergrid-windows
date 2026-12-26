using System.Text.Json;
using System.Text.Json.Serialization;

namespace TesserGrid.Core.Models;

public enum TrackAxis
{
    Column,
    Row,
}

/// <summary>
/// Binary space partitioning tree representing a Dynamic Mosaic layout where every tile
/// can be split independently into columns (left | right) or rows (top / bottom).
/// Serializes identically to `tessergrid-macos` Swift Codable and `tessergrid-linux` JSON.
/// </summary>
[JsonConverter(typeof(SplitNodeJsonConverter))]
public abstract record SplitNode
{
    public const int MaxDepth = 12;

    public sealed record Leaf(string Id) : SplitNode;

    public sealed record Split(
        string Id,
        TrackAxis Axis,
        double Ratio,
        SplitNode First,
        SplitNode Second) : SplitNode;

    public static SplitNode CreateLeaf(string? id = null) =>
        new Leaf(string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString().ToUpperInvariant() : id);

    public static SplitNode CreateSplit(
        TrackAxis axis,
        double ratio,
        SplitNode first,
        SplitNode second,
        string? id = null) =>
        new Split(
            string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString().ToUpperInvariant() : id,
            axis,
            ratio,
            first,
            second);

    public int LeafCount => this switch
    {
        Leaf => 1,
        Split s => s.First.LeafCount + s.Second.LeafCount,
        _ => 0,
    };

    public IReadOnlyList<string> GetLeafIds()
    {
        var result = new List<string>();
        CollectLeafIds(this, result);
        return result;
    }

    private static void CollectLeafIds(SplitNode node, List<string> result)
    {
        if (node is Leaf leaf)
        {
            result.Add(leaf.Id);
        }
        else if (node is Split split)
        {
            CollectLeafIds(split.First, result);
            CollectLeafIds(split.Second, result);
        }
    }

    public IReadOnlyList<string> GetSplitIds()
    {
        var result = new List<string>();
        CollectSplitIds(this, result);
        return result;
    }

    private static void CollectSplitIds(SplitNode node, List<string> result)
    {
        if (node is Split split)
        {
            result.Add(split.Id);
            CollectSplitIds(split.First, result);
            CollectSplitIds(split.Second, result);
        }
    }

    public bool ContainsLeaf(string targetId) => this switch
    {
        Leaf l => string.Equals(l.Id, targetId, StringComparison.OrdinalIgnoreCase),
        Split s => s.First.ContainsLeaf(targetId) || s.Second.ContainsLeaf(targetId),
        _ => false,
    };

    public bool ContainsSplit(string targetId) => this switch
    {
        Leaf => false,
        Split s => string.Equals(s.Id, targetId, StringComparison.OrdinalIgnoreCase) ||
                   s.First.ContainsSplit(targetId) ||
                   s.Second.ContainsSplit(targetId),
        _ => false,
    };

    public HashSet<string> LeafIdsUnderSplit(string splitId)
    {
        if (this is Split s)
        {
            if (string.Equals(s.Id, splitId, StringComparison.OrdinalIgnoreCase))
            {
                return new HashSet<string>(s.GetLeafIds(), StringComparer.OrdinalIgnoreCase);
            }
            var first = s.First.LeafIdsUnderSplit(splitId);
            if (first.Count > 0) return first;
            return s.Second.LeafIdsUnderSplit(splitId);
        }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public (TrackAxis Axis, double Ratio)? FindSplitInfo(string splitId)
    {
        if (this is Split s)
        {
            if (string.Equals(s.Id, splitId, StringComparison.OrdinalIgnoreCase))
            {
                return (s.Axis, s.Ratio);
            }
            return s.First.FindSplitInfo(splitId) ?? s.Second.FindSplitInfo(splitId);
        }
        return null;
    }

    public SplitNode Sanitize(int depth = 0, double minRatio = 0.10)
    {
        var clampedMin = double.IsFinite(minRatio) ? Math.Clamp(minRatio, 0.05, 0.45) : 0.10;
        if (this is Leaf l) return l;
        var s = (Split)this;
        if (depth >= MaxDepth)
        {
            return CreateLeaf(s.Id);
        }
        var ratio = double.IsFinite(s.Ratio)
            ? Math.Clamp(s.Ratio, clampedMin, 1.0 - clampedMin)
            : 0.5;
        return new Split(
            s.Id,
            s.Axis,
            ratio,
            s.First.Sanitize(depth + 1, clampedMin),
            s.Second.Sanitize(depth + 1, clampedMin));
    }

    public SplitNode SplittingLeaf(string leafId, TrackAxis axis, double ratio = 0.5)
    {
        if (this is Leaf l)
        {
            if (!string.Equals(l.Id, leafId, StringComparison.OrdinalIgnoreCase)) return l;
            var safeRatio = double.IsFinite(ratio) ? Math.Clamp(ratio, 0.10, 0.90) : 0.5;
            return CreateSplit(axis, safeRatio, l, CreateLeaf());
        }
        var s = (Split)this;
        return s with
        {
            First = s.First.SplittingLeaf(leafId, axis, ratio),
            Second = s.Second.SplittingLeaf(leafId, axis, ratio),
        };
    }

    public SplitNode? RemovingLeaf(string leafId)
    {
        if (this is Leaf l)
        {
            return string.Equals(l.Id, leafId, StringComparison.OrdinalIgnoreCase) ? null : l;
        }
        var s = (Split)this;
        var newFirst = s.First.RemovingLeaf(leafId);
        var newSecond = s.Second.RemovingLeaf(leafId);
        if (newFirst is null && newSecond is null) return null;
        if (newFirst is null) return newSecond;
        if (newSecond is null) return newFirst;
        return s with { First = newFirst, Second = newSecond };
    }

    public SplitNode UpdatingSplitRatio(
        string splitId,
        double proposedRatio,
        double minRatio = 0.10,
        double? snapStep = null)
    {
        if (this is Leaf || double.IsNaN(proposedRatio)) return this;
        var s = (Split)this;
        if (string.Equals(s.Id, splitId, StringComparison.OrdinalIgnoreCase))
        {
            var candidate = proposedRatio;
            if (double.IsFinite(candidate) && snapStep.HasValue && double.IsFinite(snapStep.Value) && snapStep.Value > 0)
            {
                candidate = Math.Round(candidate / snapStep.Value) * snapStep.Value;
            }
            var clampedMin = double.IsFinite(minRatio) ? Math.Clamp(minRatio, 0.05, 0.45) : 0.10;
            var clamped = Math.Clamp(candidate, clampedMin, 1.0 - clampedMin);
            return s with { Ratio = clamped };
        }
        return s with
        {
            First = s.First.UpdatingSplitRatio(splitId, proposedRatio, minRatio, snapStep),
            Second = s.Second.UpdatingSplitRatio(splitId, proposedRatio, minRatio, snapStep),
        };
    }

    public SplitNode Equalized()
    {
        if (this is Leaf) return this;
        var s = (Split)this;
        var first = s.First.Equalized();
        var second = s.Second.Equalized();
        var leftCount = CountTracksAlongAxis(first, s.Axis);
        var rightCount = CountTracksAlongAxis(second, s.Axis);
        var total = Math.Max(2, leftCount + rightCount);
        var ratio = Math.Clamp((double)leftCount / total, 0.10, 0.90);
        return s with { Ratio = ratio, First = first, Second = second };
    }

    private static int CountTracksAlongAxis(SplitNode node, TrackAxis axis)
    {
        if (node is Split s && s.Axis == axis)
        {
            return CountTracksAlongAxis(s.First, axis) + CountTracksAlongAxis(s.Second, axis);
        }
        return 1;
    }

    public static SplitNode FromRegularGrid(
        IReadOnlyList<double> columnDividers,
        IReadOnlyList<double> rowDividers)
    {
        var colEdges = new List<double> { 0.0 };
        colEdges.AddRange(columnDividers);
        colEdges.Add(1.0);

        var rowEdges = new List<double> { 0.0 };
        rowEdges.AddRange(rowDividers);
        rowEdges.Add(1.0);

        SplitNode BuildColumnRow(int colIndex)
        {
            return BuildSlice(rowEdges, 0, rowEdges.Count - 1, TrackAxis.Row, _ => CreateLeaf());
        }

        return BuildSlice(colEdges, 0, colEdges.Count - 1, TrackAxis.Column, BuildColumnRow);
    }

    private static SplitNode BuildSlice(
        IReadOnlyList<double> edges,
        int startIdx,
        int endIdx,
        TrackAxis axis,
        Func<int, SplitNode> leafBuilder)
    {
        var count = endIdx - startIdx;
        if (count <= 1) return leafBuilder(startIdx);
        var midIdx = startIdx + count / 2;
        var span = edges[endIdx] - edges[startIdx];
        var ratio = span > 1e-9 ? (edges[midIdx] - edges[startIdx]) / span : 0.5;
        return CreateSplit(
            axis,
            Math.Clamp(ratio, 0.10, 0.90),
            BuildSlice(edges, startIdx, midIdx, axis, leafBuilder),
            BuildSlice(edges, midIdx, endIdx, axis, leafBuilder));
    }

    // Built-in Dynamic Mosaic starter trees matching tessergrid-macos & tessergrid-linux 1:1
    public static SplitNode FocusAndStack() =>
        CreateSplit(
            TrackAxis.Column,
            0.62,
            CreateLeaf(),
            CreateSplit(TrackAxis.Row, 0.5, CreateLeaf(), CreateLeaf()));

    public static SplitNode UltrawideBento() =>
        CreateSplit(
            TrackAxis.Column,
            0.25,
            CreateSplit(TrackAxis.Row, 0.5, CreateLeaf(), CreateLeaf()),
            CreateSplit(
                TrackAxis.Column,
                2.0 / 3.0,
                CreateLeaf(),
                CreateSplit(TrackAxis.Row, 0.5, CreateLeaf(), CreateLeaf())));

    public static SplitNode DashboardOnePlusThree() =>
        CreateSplit(
            TrackAxis.Row,
            0.62,
            CreateLeaf(),
            CreateSplit(
                TrackAxis.Column,
                1.0 / 3.0,
                CreateLeaf(),
                CreateSplit(TrackAxis.Column, 0.5, CreateLeaf(), CreateLeaf())));

    public static bool StructurallyEqual(SplitNode? a, SplitNode? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        if (a is Leaf la && b is Leaf lb) return string.Equals(la.Id, lb.Id, StringComparison.Ordinal);
        if (a is Split sa && b is Split sb)
        {
            return string.Equals(sa.Id, sb.Id, StringComparison.Ordinal) &&
                   sa.Axis == sb.Axis &&
                   Math.Abs(sa.Ratio - sb.Ratio) <= 1e-9 &&
                   StructurallyEqual(sa.First, sb.First) &&
                   StructurallyEqual(sa.Second, sb.Second);
        }
        return false;
    }
}

public sealed class SplitNodeJsonConverter : JsonConverter<SplitNode>
{
    public override SplitNode? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        using var doc = JsonDocument.ParseValue(ref reader);
        return DecodeElement(doc.RootElement);
    }

    public static SplitNode DecodeElement(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("SplitNode must be a JSON object.");
        }

        if (root.TryGetProperty("leaf", out var leafEl) && leafEl.ValueKind == JsonValueKind.Object)
        {
            if (leafEl.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
            {
                return new SplitNode.Leaf(idEl.GetString()!);
            }
            throw new JsonException("SplitNode.leaf is missing string 'id'.");
        }

        if (root.TryGetProperty("split", out var splitEl) && splitEl.ValueKind == JsonValueKind.Object)
        {
            var id = splitEl.GetProperty("id").GetString() ?? throw new JsonException("SplitNode.split missing 'id'.");
            var axisRaw = splitEl.GetProperty("axis").GetString() ?? throw new JsonException("SplitNode.split missing 'axis'.");
            var axis = axisRaw.ToLowerInvariant() switch
            {
                "column" => TrackAxis.Column,
                "row" => TrackAxis.Row,
                _ => throw new JsonException($"Invalid SplitNode axis '{axisRaw}'."),
            };
            var ratio = splitEl.GetProperty("ratio").GetDouble();
            var first = DecodeElement(splitEl.GetProperty("first"));
            var second = DecodeElement(splitEl.GetProperty("second"));
            return new SplitNode.Split(id, axis, ratio, first, second);
        }

        throw new JsonException("SplitNode must contain either 'leaf' or 'split'.");
    }

    public override void Write(Utf8JsonWriter writer, SplitNode value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value is SplitNode.Leaf leaf)
        {
            writer.WriteStartObject("leaf");
            writer.WriteString("id", leaf.Id);
            writer.WriteEndObject();
        }
        else if (value is SplitNode.Split split)
        {
            writer.WriteStartObject("split");
            writer.WriteString("id", split.Id);
            writer.WriteString("axis", split.Axis == TrackAxis.Column ? "column" : "row");
            writer.WriteNumber("ratio", split.Ratio);
            writer.WritePropertyName("first");
            Write(writer, split.First, options);
            writer.WritePropertyName("second");
            Write(writer, split.Second, options);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }
}
