using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class GeometryTests
{
    private static readonly GridRect Screen1080 = new(0, 0, 1920, 1080);

    [Fact]
    public void UsableBounds_InsetsByOuterMargin()
    {
        var layout = GridLayout.Uniform("2x4", 2, 4, outerMargin: 10, cellGap: 8);
        var usable = FrameCalculator.UsableBounds(layout, Screen1080);
        Assert.Equal(new GridRect(10, 10, 1900, 1060), usable);
    }

    [Fact]
    public void RectForSpan_RespectsOuterMarginAndCellGap()
    {
        var layout = GridLayout.Uniform("2x2", 2, 2, outerMargin: 10, cellGap: 10);
        var topLeft = FrameCalculator.RectForSpan(CellSpan.Single(0, 0), layout, new GridRect(0, 0, 1020, 1020));
        var topRight = FrameCalculator.RectForSpan(CellSpan.Single(0, 1), layout, new GridRect(0, 0, 1020, 1020));
        var full = FrameCalculator.RectForSpan(new CellSpan(0, 1, 0, 1), layout, new GridRect(0, 0, 1020, 1020));

        // Usable = [10..1010] (1000px). Midpoint = 510. Half-gap = 5.
        Assert.Equal(10, topLeft.X);
        Assert.Equal(495, topLeft.Width);
        Assert.Equal(515, topRight.X);
        Assert.Equal(495, topRight.Width);
        Assert.Equal(10, topRight.X - topLeft.MaxX); // Exact 10px gap
        Assert.Equal(new GridRect(10, 10, 1000, 1000), full);
    }

    [Fact]
    public void DividerPositions_AlignWithUsableFractions()
    {
        var layout = GridLayout.Uniform("2x4", 2, 4, outerMargin: 0, cellGap: 0);
        var cols = FrameCalculator.DividerPositions(TrackAxis.Column, layout, new GridRect(0, 0, 1000, 500));
        var rows = FrameCalculator.DividerPositions(TrackAxis.Row, layout, new GridRect(0, 0, 1000, 500));

        Assert.Equal([250, 500, 750], cols);
        Assert.Equal([250], rows);
    }

    [Fact]
    public void ZoneHitTester_AutoSpansAcrossRegularDividerAndCorner()
    {
        var layout = GridLayout.Uniform("2x2", 2, 2, outerMargin: 0, cellGap: 0);
        var container = new GridRect(0, 0, 1000, 1000);

        // Single cell center
        var single = ZoneHitTester.HitTestTarget(new GridPoint(200, 200), layout, container, dividerSpanThreshold: 24);
        Assert.Equal(SnapTarget.FromRegular(CellSpan.Single(0, 0)), single);

        // Near vertical divider (x = 500, y = 200) -> spans top row across both columns
        var horizSpan = ZoneHitTester.HitTestTarget(new GridPoint(496, 200), layout, container, dividerSpanThreshold: 24);
        Assert.Equal(SnapTarget.FromRegular(new CellSpan(0, 0, 0, 1)), horizSpan);

        // Near center corner (500, 500) -> spans all 4 cells
        var cornerSpan = ZoneHitTester.HitTestTarget(new GridPoint(502, 498), layout, container, dividerSpanThreshold: 24);
        Assert.Equal(SnapTarget.FromRegular(new CellSpan(0, 1, 0, 1)), cornerSpan);
    }

    [Fact]
    public void ZoneHitTester_ZeroThresholdNeverAutoSpans()
    {
        var layout = GridLayout.Uniform("2x2", 2, 2, outerMargin: 0, cellGap: 0);
        var container = new GridRect(0, 0, 1000, 1000);

        var target = ZoneHitTester.HitTestTarget(new GridPoint(499, 499), layout, container, dividerSpanThreshold: 0);
        Assert.Equal(SnapTarget.FromRegular(CellSpan.Single(0, 0)), target);
    }

    [Fact]
    public void SemanticVersion_ParsesAndComparesCorrectly()
    {
        Assert.True(SemanticVersion.TryParse("v0.1.6", out var v016));
        Assert.True(SemanticVersion.TryParse("0.2.0", out var v020));
        Assert.True(SemanticVersion.TryParse("0.1.6", out var v016Plain));

        Assert.Equal(v016, v016Plain);
        Assert.True(v020 > v016);
        Assert.False(v016 > v020);
        Assert.False(SemanticVersion.TryParse("not-a-version", out _));
    }

    [Fact]
    public void SemanticVersion_HandlesTwoPartPrereleaseBuildAndInvalidInputs()
    {
        Assert.Equal(new SemanticVersion(1, 2, 0), SemanticVersion.Parse("1.2"));
        Assert.Equal(new SemanticVersion(2, 3, 4), SemanticVersion.Parse("  V2.3.4-rc.1+build.99  "));
        Assert.Equal("2.3.4", new SemanticVersion(2, 3, 4).ToString());

        Assert.True(new SemanticVersion(1, 0, 0) < new SemanticVersion(1, 0, 1));
        Assert.True(new SemanticVersion(1, 0, 1) <= new SemanticVersion(1, 0, 1));
        Assert.True(new SemanticVersion(1, 2, 0) >= new SemanticVersion(1, 1, 9));
        Assert.Equal(0, new SemanticVersion(3, 1, 4).CompareTo(new SemanticVersion(3, 1, 4)));

        Assert.Null(SemanticVersion.Parse(null));
        Assert.Null(SemanticVersion.Parse("   "));
        Assert.Null(SemanticVersion.Parse("1"));
        Assert.Null(SemanticVersion.Parse("1.2.3.4"));
        Assert.Null(SemanticVersion.Parse("-1.0.0"));
        Assert.Null(SemanticVersion.Parse("1.-2.0"));
        Assert.Null(SemanticVersion.Parse("1.2.-3"));
    }

    [Fact]
    public void GridRect_StandardizesInvertedZeroAndNegativeDimensions()
    {
        var inverted = new GridRect(100, 200, -40, -60);
        Assert.Equal(0, inverted.Area);

        var std = inverted.Standardized();
        Assert.Equal(new GridRect(60, 140, 40, 60), std);
        Assert.Equal(60, std.MinX);
        Assert.Equal(100, std.MaxX);
        Assert.Equal(80, std.MidX);
        Assert.Equal(140, std.MinY);
        Assert.Equal(200, std.MaxY);
        Assert.Equal(170, std.MidY);
        Assert.Equal(2400, std.Area);

        var zero = new GridRect(10, 20, 0, 0);
        Assert.Equal(0, zero.Area);
        Assert.True(zero.Contains(new GridPoint(10, 20)));
        Assert.False(zero.Contains(new GridPoint(11, 20)));
    }

    [Fact]
    public void GridRect_ContainsIntersectUnionInsetAndFramesAlign_HandleEdgeCases()
    {
        var a = new GridRect(100, 100, -100, -100); // Standardized: (0,0,100,100)
        var b = new GridRect(50, 50, 100, 100);
        var touching = new GridRect(100, 0, 50, 100);
        var disjoint = new GridRect(200, 200, 50, 50);

        // Contains inclusive on edges and works on inverted rect
        Assert.True(a.Contains(new GridPoint(0, 0)));
        Assert.True(a.Contains(new GridPoint(100, 100)));
        Assert.False(a.Contains(new GridPoint(101, 50)));

        // Intersect
        Assert.Equal(new GridRect(50, 50, 50, 50), a.Intersect(b));
        Assert.Null(a.Intersect(touching)); // Zero-width touching edge -> null
        Assert.Null(a.Intersect(disjoint));

        // Union
        Assert.Equal(new GridRect(0, 0, 150, 150), a.Union(b));
        Assert.Equal(new GridRect(0, 0, 250, 250), a.Union(disjoint));

        // InsetBy: normal, over-inset clamped to 0, negative outset
        Assert.Equal(new GridRect(10, 20, 80, 60), a.InsetBy(10, 20));
        var overInset = a.InsetBy(80, 80);
        Assert.Equal(0, overInset.Width);
        Assert.Equal(0, overInset.Height);
        Assert.Equal(new GridRect(-5, -5, 110, 110), a.InsetBy(-5, -5));

        // FramesAlign compares standardized rects within tolerance
        Assert.True(GridRect.FramesAlign(a, new GridRect(0, 0, 100, 100), tolerance: 0));
        Assert.True(GridRect.FramesAlign(b, new GridRect(58, 42, 92, 108), tolerance: 8));
        Assert.False(GridRect.FramesAlign(b, new GridRect(59, 50, 100, 100), tolerance: 8));
    }

    [Fact]
    public void UsableBounds_ClampsExcessiveMarginAndTinyContainers()
    {
        var hugeMarginLayout = GridLayout.Uniform("Huge", 2, 2, outerMargin: 500, cellGap: 0);
        var container = new GridRect(-1920, -1080, 200, 100);
        var usable = FrameCalculator.UsableBounds(hugeMarginLayout, container);

        // Margin clamped to 45% of min(200, 100) = 45
        Assert.Equal(-1875, usable.X, 5);
        Assert.Equal(-1035, usable.Y, 5);
        Assert.Equal(110, usable.Width, 5);
        Assert.Equal(10, usable.Height, 5);

        // Degenerate zero-size container still produces >= 1x1 usable bounds
        var tinyUsable = FrameCalculator.UsableBounds(hugeMarginLayout, new GridRect(50, 50, 0, 0));
        Assert.Equal(1.0, tinyUsable.Width);
        Assert.Equal(1.0, tinyUsable.Height);
    }

    [Fact]
    public void NormalizedFractionAndMosaicRatio_ClampOutOfBoundsAndNonFiniteInputs()
    {
        var layout = GridLayout.Uniform("2x2", 2, 2, outerMargin: 0, cellGap: 0);
        var container = new GridRect(100, 200, 1000, 500);

        Assert.Equal(0.0, FrameCalculator.NormalizedFraction(-50, TrackAxis.Column, layout, container));
        Assert.Equal(1.0, FrameCalculator.NormalizedFraction(5000, TrackAxis.Column, layout, container));
        Assert.Equal(0.5, FrameCalculator.NormalizedFraction(600, TrackAxis.Column, layout, container), 5);
        Assert.Equal(0.5, FrameCalculator.NormalizedFraction(double.NaN, TrackAxis.Column, layout, container));
        Assert.Equal(1.0, FrameCalculator.NormalizedFraction(double.PositiveInfinity, TrackAxis.Row, layout, container));
        Assert.Equal(0.0, FrameCalculator.NormalizedFraction(double.NegativeInfinity, TrackAxis.Row, layout, container));

        var colDiv = new ResolvedMosaicDivider("d1", TrackAxis.Column, 600, container, 0.5, 50, 50);
        var rowDiv = new ResolvedMosaicDivider("d2", TrackAxis.Row, 450, container, 0.5, 50, 50);
        var zeroBoundsDiv = new ResolvedMosaicDivider("d3", TrackAxis.Column, 0, new GridRect(0, 0, 0, 0), 0.5, 50, 50);

        Assert.Equal(0.5, FrameCalculator.NormalizedMosaicRatio(600, colDiv), 5);
        Assert.Equal(0.5, FrameCalculator.NormalizedMosaicRatio(450, rowDiv), 5);
        Assert.Equal(0.5, FrameCalculator.NormalizedMosaicRatio(double.NaN, colDiv));
        Assert.Equal(1.0, FrameCalculator.NormalizedMosaicRatio(double.PositiveInfinity, rowDiv));
        Assert.Equal(0.0, FrameCalculator.NormalizedMosaicRatio(double.NegativeInfinity, colDiv));
        Assert.Equal(0.5, FrameCalculator.NormalizedMosaicRatio(100, zeroBoundsDiv));
    }

    [Fact]
    public void NearestTarget_HandlesPartialOverlapAndOutsideFallbackForRegularAndMosaic()
    {
        var regular = GridLayout.Uniform("2x2", 2, 2, outerMargin: 0, cellGap: 0);
        var bounds = new GridRect(0, 0, 1000, 1000);

        // Small window (<35% of tile area) inside bottom-right cell falls back to largest overlap
        var smallWindow = new GridRect(700, 700, 100, 100);
        Assert.Equal(SnapTarget.FromRegular(CellSpan.Single(1, 1)), FrameCalculator.NearestTarget(smallWindow, regular, bounds));

        // Window completely outside bounds falls back to closest tile center
        var farRight = new GridRect(2500, 100, 100, 100);
        Assert.Equal(SnapTarget.FromRegular(CellSpan.Single(0, 1)), FrameCalculator.NearestTarget(farRight, regular, bounds));

        // Mosaic partial overlap and outside fallback
        var mosaic = GridLayout.Mosaic("Focus", SplitNode.FocusAndStack(), outerMargin: 0, cellGap: 0);
        var tiles = FrameCalculator.ResolveTiles(mosaic, bounds);
        var smallInFocus = new GridRect(50, 50, 80, 80);
        Assert.Equal(tiles[0].Target, FrameCalculator.NearestTarget(smallInFocus, mosaic, bounds));

        var farBottomRight = new GridRect(2000, 2000, 50, 50);
        Assert.Equal(tiles[2].Target, FrameCalculator.NearestTarget(farBottomRight, mosaic, bounds));
    }

    [Fact]
    public void ZoneHitTester_MosaicAutoSpansAcrossSiblingBoundariesAndSupportsClampOutsideFalse()
    {
        var mosaic = GridLayout.Mosaic("Focus", SplitNode.FocusAndStack(), outerMargin: 0, cellGap: 10);
        var container = new GridRect(0, 0, 1000, 1000);
        var tiles = FrameCalculator.ResolveTiles(mosaic, container);

        // Point outside bounds with clampOutside: false returns null
        Assert.Null(ZoneHitTester.HitTestTarget(new GridPoint(-10, 500), mosaic, container, clampOutside: false));
        Assert.Null(ZoneHitTester.HitTestTarget(new GridPoint(1050, 500), GridLayout.Uniform("2x2", 2, 2), container, clampOutside: false));

        // Point outside bounds with clampOutside: true clamps to edge tile
        var clamped = ZoneHitTester.HitTestTarget(new GridPoint(-500, 500), mosaic, container, dividerSpanThreshold: 0, clampOutside: true);
        Assert.Equal(tiles[0].Target, clamped);

        // Point near the column split at x=620, y=200 spans focus tile + top-right tile
        var twoTileSpan = ZoneHitTester.HitTestTarget(new GridPoint(620, 200), mosaic, container, dividerSpanThreshold: 24);
        var mos2 = Assert.IsType<SnapTarget.Mosaic>(twoTileSpan);
        Assert.Equal(2, mos2.LeafIds.Count);
        Assert.Contains(tiles[0].LeafId!, mos2.LeafIds);
        Assert.Contains(tiles[1].LeafId!, mos2.LeafIds);

        // Point near the T-junction at x=620, y=500 spans all 3 tiles
        var threeTileSpan = ZoneHitTester.HitTestTarget(new GridPoint(620, 500), mosaic, container, dividerSpanThreshold: 24);
        var mos3 = Assert.IsType<SnapTarget.Mosaic>(threeTileSpan);
        Assert.Equal(3, mos3.LeafIds.Count);

        // Point inside gap with threshold = 0 falls back to nearest mosaic tile
        var inGap = ZoneHitTester.HitTestTarget(new GridPoint(620, 200), mosaic, container, dividerSpanThreshold: 0);
        var single = Assert.IsType<SnapTarget.Mosaic>(inGap);
        Assert.Single(single.LeafIds);
    }
}
