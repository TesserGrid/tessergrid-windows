using TesserGrid.Core.Models;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class GridLayoutTests
{
    [Fact]
    public void StarterPresets_ContainsAllSevenMarkedAsDefault()
    {
        var presets = GridLayout.StarterPresets();
        Assert.Equal(7, presets.Count);
        Assert.All(presets, p => Assert.True(p.IsDefault));
        Assert.Equal(7, GridLayout.GetDefaultLayouts(presets).Count);
        Assert.Empty(GridLayout.GetCustomLayouts(presets));
    }

    [Fact]
    public void AddAndRemoveTrack_MaintainsUniformityForUniformGrid()
    {
        var layout = GridLayout.Uniform("Test", 2, 2);
        var added = layout.AddTrack(TrackAxis.Column);
        Assert.NotNull(added);
        Assert.Equal(3, added!.ColumnCount);
        Assert.True(added.IsUniform(TrackAxis.Column));

        var removed = added.RemoveTrack(TrackAxis.Column);
        Assert.NotNull(removed);
        Assert.Equal(2, removed!.ColumnCount);
        Assert.True(removed.IsUniform(TrackAxis.Column));
    }

    [Fact]
    public void AddTrack_SplitsWidestTrackWhenNonUniform()
    {
        var layout = new GridLayout(null, "Asymmetric", [0.25], []);
        Assert.False(layout.IsUniform(TrackAxis.Column));

        var added = layout.AddTrack(TrackAxis.Column);
        Assert.NotNull(added);
        Assert.Equal(3, added!.ColumnCount);
        // Widest track was [0.25..1.0], midpoint is 0.625
        Assert.Equal(0.25, added.ColumnDividers[0], 5);
        Assert.Equal(0.625, added.ColumnDividers[1], 5);
    }

    [Fact]
    public void MoveDivider_SnapsAndClampsToMinTrackFraction()
    {
        var layout = GridLayout.Uniform("Test", 1, 3, minTrackFraction: 0.1);
        var snapped = layout.MoveDivider(TrackAxis.Column, 0, 0.24, snapStep: 0.05);
        Assert.NotNull(snapped);
        Assert.Equal(0.25, snapped!.Value.Value, 5);

        // Attempt to drag past second divider (0.6667) -> clamped to second - 0.1
        var clamped = layout.MoveDivider(TrackAxis.Column, 0, 0.95);
        Assert.NotNull(clamped);
        Assert.True(clamped!.Value.Value <= layout.ColumnDividers[1] - 0.1 + 1e-6);
    }

    [Fact]
    public void Equalize_ResetsColumnsOrRowsIndependently()
    {
        var layout = new GridLayout(null, "Skewed", [0.2, 0.8], [0.3]);
        var eqCols = layout.Equalize(TrackAxis.Column);
        Assert.True(eqCols.IsUniform(TrackAxis.Column));
        Assert.False(eqCols.IsUniform(TrackAxis.Row));

        var eqAll = layout.Equalize();
        Assert.True(eqAll.IsUniform(TrackAxis.Column));
        Assert.True(eqAll.IsUniform(TrackAxis.Row));
    }

    [Fact]
    public void Constructor_SanitizesNaNInfinityOutOfRangeAndCrowdedDividers()
    {
        var layout = new GridLayout(
            id: "   ",
            name: "Dirty",
            columnDividers: [double.NaN, double.PositiveInfinity, double.NegativeInfinity, -0.5, 0.0, 1.0, 1.5, 0.5, 0.501, 0.12, 0.99],
            rowDividers: [0.02, 0.03, 0.98],
            outerMargin: double.NaN,
            cellGap: -20,
            minTrackFraction: double.PositiveInfinity);

        Assert.False(string.IsNullOrWhiteSpace(layout.Id));
        Assert.Equal(8, layout.OuterMargin);
        Assert.Equal(0, layout.CellGap);
        Assert.Equal(GridLayout.DefaultMinTrackFraction, layout.MinTrackFraction);

        // Verify strictly ascending and every track >= MinTrackFraction
        var colFracs = layout.ColumnFractions;
        Assert.All(colFracs, f => Assert.True(f >= layout.MinTrackFraction - 1e-6));
        for (var i = 1; i < layout.ColumnDividers.Count; i++)
        {
            Assert.True(layout.ColumnDividers[i] > layout.ColumnDividers[i - 1]);
        }

        var rowFracs = layout.RowFractions;
        Assert.All(rowFracs, f => Assert.True(f >= layout.MinTrackFraction - 1e-6));
    }

    [Fact]
    public void OneByOneGrid_EnforcesMinimumTrackAndDividerLimits()
    {
        var single = GridLayout.Uniform("Single", 1, 1);
        Assert.Equal(1, single.ColumnCount);
        Assert.Equal(1, single.RowCount);
        Assert.Equal(1, single.TileCount);
        Assert.Equal("1 × 1", single.SummaryLabel);
        Assert.Empty(single.ColumnDividers);
        Assert.Empty(single.RowDividers);
        Assert.Equal(SnapTarget.FromRegular(CellSpan.Single(0, 0)), single.FullGridTarget);

        Assert.Null(single.RemoveTrack(TrackAxis.Column));
        Assert.Null(single.RemoveTrack(TrackAxis.Row));
        Assert.Null(single.RemoveDivider(TrackAxis.Column, 0));
        Assert.Null(single.MoveDivider(TrackAxis.Column, 0, 0.5));
    }

    [Fact]
    public void AddRemoveAndMoveDivider_RespectLimitsAndInvalidArguments()
    {
        // High minTrackFraction = 0.45 allows at most 2 tracks (each 0.5 >= 0.45; 3 tracks would be 0.333 < 0.45)
        var tight = new GridLayout("t1", "Tight", [0.5], [], minTrackFraction: 0.45);
        Assert.Null(tight.AddTrack(TrackAxis.Column));

        // Non-uniform layout where widest span < 2 * minTrackFraction also refuses AddTrack
        var crowded = new GridLayout("t2", "Crowded", [0.30, 0.65], [], minTrackFraction: 0.25);
        Assert.Null(crowded.AddTrack(TrackAxis.Column));

        // Non-uniform RemoveTrack merges the pair with smallest combined span
        var asymmetric = new GridLayout("a1", "Asym", [0.15, 0.30, 0.80], []);
        var removed = asymmetric.RemoveTrack(TrackAxis.Column);
        Assert.NotNull(removed);
        // Tracks: 0.15, 0.15, 0.50, 0.20 -> smallest pair is 0.15+0.15 (divider 0 at 0.15)
        Assert.Equal([0.30, 0.80], removed!.ColumnDividers);

        // Out-of-bounds RemoveDivider and MoveDivider
        Assert.Null(asymmetric.RemoveDivider(TrackAxis.Column, -1));
        Assert.Null(asymmetric.RemoveDivider(TrackAxis.Column, 3));
        Assert.Null(asymmetric.MoveDivider(TrackAxis.Column, -1, 0.5));
        Assert.Null(asymmetric.MoveDivider(TrackAxis.Column, 3, 0.5));
        Assert.Null(asymmetric.MoveDivider(TrackAxis.Column, 0, double.NaN));

        // Infinity clamps to valid bounds without producing NaN
        var high = asymmetric.MoveDivider(TrackAxis.Column, 0, double.PositiveInfinity, snapStep: 0.05);
        Assert.NotNull(high);
        Assert.True(double.IsFinite(high!.Value.Value));
        Assert.True(high.Value.Value <= 0.30 - asymmetric.MinTrackFraction + 1e-6);

        var low = asymmetric.MoveDivider(TrackAxis.Column, 0, double.NegativeInfinity, snapStep: double.PositiveInfinity);
        Assert.NotNull(low);
        Assert.Equal(asymmetric.MinTrackFraction, low!.Value.Value, 5);

        // Regular mutators return null on mosaic layouts
        var mosaic = GridLayout.Mosaic("M", SplitNode.FocusAndStack());
        Assert.Null(mosaic.AddTrack(TrackAxis.Column));
        Assert.Null(mosaic.RemoveTrack(TrackAxis.Column));
        Assert.Null(mosaic.RemoveDivider(TrackAxis.Column, 0));
        Assert.Null(mosaic.MoveDivider(TrackAxis.Column, 0, 0.5));
    }

    [Fact]
    public void ClampTarget_FallsBackOnStaleMosaicLeafIdsAndKindMismatch()
    {
        var mosaic = GridLayout.Mosaic("Focus", SplitNode.FocusAndStack());
        var firstLeaf = mosaic.MosaicRoot!.GetLeafIds()[0];
        var secondLeaf = mosaic.MosaicRoot.GetLeafIds()[1];

        // Mixed valid + stale keeps only valid
        var partial = mosaic.ClampTarget(SnapTarget.FromMosaic(["STALE-ID", secondLeaf]));
        Assert.Equal(SnapTarget.FromMosaic([secondLeaf]), partial);

        // All stale falls back to first leaf
        var allStale = mosaic.ClampTarget(SnapTarget.FromMosaic(["STALE-1", "STALE-2"]));
        Assert.Equal(SnapTarget.FromMosaic([firstLeaf]), allStale);

        // Regular target on mosaic falls back to first leaf
        var regOnMosaic = mosaic.ClampTarget(SnapTarget.FromRegular(CellSpan.Single(0, 0)));
        Assert.Equal(SnapTarget.FromMosaic([firstLeaf]), regOnMosaic);

        // Mosaic target on regular layout falls back to cell (0,0)
        var regular = GridLayout.Uniform("2x2", 2, 2);
        var mosOnReg = regular.ClampTarget(SnapTarget.FromMosaic([firstLeaf]));
        Assert.Equal(SnapTarget.FromRegular(CellSpan.Single(0, 0)), mosOnReg);
    }

    [Fact]
    public void CellSpan_HandlesInvertedIndicesClampMoveExpandAndShrinkBoundaries()
    {
        var span = new CellSpan(2, -1, 3, 1);
        Assert.Equal(0, span.RowStart);
        Assert.Equal(2, span.RowEnd);
        Assert.Equal(1, span.ColStart);
        Assert.Equal(3, span.ColEnd);
        Assert.Equal(3, span.RowCount);
        Assert.Equal(3, span.ColumnCount);
        Assert.Equal(9, span.CellCount);
        Assert.False(span.IsSingleCell);
        Assert.True(span.Contains(1, 2));
        Assert.False(span.Contains(0, 0));

        // Clamp to 2x2
        var clamped = span.Clamp(2, 2);
        Assert.Equal(new CellSpan(0, 1, 1, 1), clamped);

        // Single cell move at boundaries stays in bounds
        var corner = CellSpan.Single(0, 0);
        Assert.True(corner.IsSingleCell);
        Assert.Equal(corner, corner.Move(GridDirection.Left, 2, 2));
        Assert.Equal(corner, corner.Move(GridDirection.Up, 2, 2));
        Assert.Equal(CellSpan.Single(0, 1), corner.Move(GridDirection.Right, 2, 2));
        Assert.Equal(CellSpan.Single(1, 0), corner.Move(GridDirection.Down, 2, 2));

        // Expand and Shrink all 4 directions
        var expanded = CellSpan.Single(1, 1)
            .Expand(GridDirection.Left, 3, 3)
            .Expand(GridDirection.Right, 3, 3)
            .Expand(GridDirection.Up, 3, 3)
            .Expand(GridDirection.Down, 3, 3);
        Assert.Equal(new CellSpan(0, 2, 0, 2), expanded);

        Assert.Equal(new CellSpan(0, 2, 0, 1), expanded.Shrink(GridDirection.Left, 3, 3));
        Assert.Equal(new CellSpan(0, 2, 1, 2), expanded.Shrink(GridDirection.Right, 3, 3));
        Assert.Equal(new CellSpan(0, 1, 0, 2), expanded.Shrink(GridDirection.Up, 3, 3));
        Assert.Equal(new CellSpan(1, 2, 0, 2), expanded.Shrink(GridDirection.Down, 3, 3));

        // Shrinking single cell is a no-op
        Assert.Equal(corner, corner.Shrink(GridDirection.Left, 2, 2));
        Assert.Equal(corner, corner.Shrink(GridDirection.Up, 2, 2));
    }

    [Fact]
    public void SnapTargetAndLayoutsEqual_CheckStructuralEqualityAndTileContainment()
    {
        var m1 = SnapTarget.FromMosaic(["B", "A", "A", " "]);
        var m2 = SnapTarget.FromMosaic(["A", "B"]);
        Assert.Equal(m1, m2);
        Assert.Equal(m1.GetHashCode(), m2.GetHashCode());
        Assert.Equal(2, m1.TileCount);
        Assert.False(m1.IsSingleTile);

        var tileA = new ResolvedTile("A", 1, new(0, 0, 100, 100), null, "A");
        var tileC = new ResolvedTile("C", 3, new(0, 0, 100, 100), null, "C");
        Assert.True(m1.ContainsTile(tileA));
        Assert.False(m1.ContainsTile(tileC));

        var regTile = new ResolvedTile("r0c1", 2, new(0, 0, 100, 100), CellSpan.Single(0, 1), null);
        Assert.Equal("R1 · C2", regTile.Label);
        Assert.True(SnapTarget.FromRegular(new CellSpan(0, 0, 0, 1)).ContainsTile(regTile));

        var baseLayout = GridLayout.Uniform("L", 2, 2, id: "ID-1");
        Assert.True(GridLayout.LayoutsEqual(baseLayout, baseLayout with { }));
        Assert.False(GridLayout.LayoutsEqual(baseLayout, null));
        Assert.False(GridLayout.LayoutsEqual(baseLayout, baseLayout with { Name = "Other" }));
        Assert.False(GridLayout.LayoutsEqual(baseLayout, baseLayout with { CellGap = 12 }));
        Assert.False(GridLayout.LayoutsEqual(baseLayout, baseLayout with { IsDefault = true }));
    }
}
