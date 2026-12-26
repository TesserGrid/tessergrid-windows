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
}
