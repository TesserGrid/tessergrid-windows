using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class MosaicLayoutTests
{
    private static readonly GridRect Bounds = new(0, 0, 1600, 900);

    [Fact]
    public void FocusAndStack_ResolvesThreeTilesAndTwoDividers()
    {
        var layout = GridLayout.Mosaic("Focus + Stack", SplitNode.FocusAndStack(), outerMargin: 0, cellGap: 0);
        var (tiles, dividers) = FrameCalculator.MosaicGeometry(layout, Bounds);

        Assert.Equal(3, tiles.Count);
        Assert.Equal(2, dividers.Count);
        Assert.Equal("Tile 1", tiles[0].Label);
        Assert.Equal(60, dividers[0].FirstPercent);
        Assert.Equal(40, dividers[0].SecondPercent);
    }

    [Fact]
    public void SplitRemoveAndEqualizeMosaicTile_UpdatesLeafCountAndRatios()
    {
        var layout = GridLayout.Mosaic("Focus + Stack", SplitNode.FocusAndStack());
        var leafId = layout.MosaicRoot!.GetLeafIds()[0];

        var split = layout.SplitMosaicTile(leafId, TrackAxis.Row, 0.4);
        Assert.NotNull(split);
        Assert.Equal(4, split!.TileCount);

        var equalized = split.Equalize();
        var rootSplit = Assert.IsType<SplitNode.Split>(equalized.MosaicRoot);
        Assert.Equal(0.5, rootSplit.Ratio, 5);

        var firstLeaf = equalized.MosaicRoot!.GetLeafIds()[0];
        var merged = equalized.RemoveMosaicTile(firstLeaf);
        Assert.NotNull(merged);
        Assert.Equal(3, merged!.TileCount);
    }

    [Fact]
    public void ConvertRegularToMosaic_PreservesTileRects()
    {
        var regular = GridLayout.Uniform("2x3", 2, 3, outerMargin: 8, cellGap: 8);
        var mosaic = regular.ConvertedToMosaic();

        Assert.True(mosaic.IsMosaic);
        Assert.Equal(6, mosaic.TileCount);

        var regTiles = FrameCalculator.ResolveTiles(regular, Bounds);
        var mosTiles = FrameCalculator.ResolveTiles(mosaic, Bounds);
        Assert.Equal(regTiles.Count, mosTiles.Count);
        foreach (var rt in regTiles)
        {
            Assert.Contains(mosTiles, mt => GridRect.FramesAlign(mt.Rect, rt.Rect, tolerance: 2));
        }
    }

    [Fact]
    public void MosaicNavigation_MoveExpandAndShrinkWorkAcrossSplitTiles()
    {
        var layout = GridLayout.Mosaic("Focus + Stack", SplitNode.FocusAndStack(), outerMargin: 0, cellGap: 0);
        var tiles = FrameCalculator.ResolveTiles(layout, Bounds);
        var leftTarget = tiles[0].Target; // Big left focus tile

        var movedRight = FrameCalculator.MovedTarget(leftTarget, GridDirection.Right, layout, Bounds);
        Assert.NotEqual(leftTarget, movedRight);

        var expandedRight = FrameCalculator.ExpandedTarget(leftTarget, GridDirection.Right, layout, Bounds);
        Assert.True(expandedRight.TileCount >= 2);

        var shrunk = FrameCalculator.ShrunkTarget(expandedRight, GridDirection.Left, layout, Bounds);
        Assert.Equal(leftTarget, shrunk);
    }
}
