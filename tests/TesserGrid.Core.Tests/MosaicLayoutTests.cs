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
        Assert.Equal(62, dividers[0].FirstPercent);
        Assert.Equal(38, dividers[0].SecondPercent);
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

    [Fact]
    public void RemoveMosaicTile_RefusesSingleLeafAndUnknownLeaf()
    {
        var single = GridLayout.Mosaic("Single", SplitNode.CreateLeaf("ONLY-LEAF"));
        Assert.Equal("1 tile", single.SummaryLabel);
        Assert.Null(single.RemoveMosaicTile("ONLY-LEAF"));
        Assert.Null(single.RemoveMosaicTile("UNKNOWN"));
        Assert.Null(single.MosaicRoot!.RemovingLeaf("ONLY-LEAF"));
        Assert.Null(single.SplitMosaicTile("UNKNOWN", TrackAxis.Column));
        Assert.Null(single.MoveMosaicDivider("UNKNOWN-SPLIT", 0.5));
    }

    [Fact]
    public void SplitNode_DeepNestingIsTruncatedAtMaxDepthAndSanitizesBadRatios()
    {
        // Build a 16-level deep tree with NaN and out-of-range ratios
        SplitNode node = SplitNode.CreateLeaf("DEEP-LEAF");
        for (var i = 0; i < SplitNode.MaxDepth + 4; i++)
        {
            var ratio = i % 3 == 0 ? double.NaN : (i % 3 == 1 ? 0.01 : 0.99);
            node = SplitNode.CreateSplit(
                i % 2 == 0 ? TrackAxis.Column : TrackAxis.Row,
                ratio,
                node,
                SplitNode.CreateLeaf($"SIB-{i}"),
                $"SPLIT-{i}");
        }

        var sanitized = node.Sanitize(minRatio: 0.15);
        int Depth(SplitNode n) => n is SplitNode.Split s ? 1 + Math.Max(Depth(s.First), Depth(s.Second)) : 0;

        Assert.Equal(SplitNode.MaxDepth, Depth(sanitized));
        foreach (var splitId in sanitized.GetSplitIds())
        {
            var info = sanitized.FindSplitInfo(splitId);
            Assert.NotNull(info);
            Assert.True(double.IsFinite(info!.Value.Ratio));
            Assert.InRange(info.Value.Ratio, 0.15, 0.85);
        }
    }

    [Fact]
    public void SplitNode_FindSplitInfoLeafIdsUnderSplitAndStructurallyEqualWorkRecursively()
    {
        var tree = SplitNode.CreateSplit(
            TrackAxis.Column,
            0.4,
            SplitNode.CreateLeaf("L1"),
            SplitNode.CreateSplit(
                TrackAxis.Row,
                0.6,
                SplitNode.CreateLeaf("L2"),
                SplitNode.CreateLeaf("L3"),
                "S-INNER"),
            "S-ROOT");

        var rootInfo = tree.FindSplitInfo("s-root");
        Assert.NotNull(rootInfo);
        Assert.Equal(TrackAxis.Column, rootInfo!.Value.Axis);
        Assert.Equal(0.4, rootInfo.Value.Ratio, 5);

        var innerInfo = tree.FindSplitInfo("S-INNER");
        Assert.NotNull(innerInfo);
        Assert.Equal(TrackAxis.Row, innerInfo!.Value.Axis);
        Assert.Equal(0.6, innerInfo.Value.Ratio, 5);
        Assert.Null(tree.FindSplitInfo("MISSING"));

        var innerLeaves = tree.LeafIdsUnderSplit("S-INNER");
        Assert.Equal(2, innerLeaves.Count);
        Assert.Contains("L2", innerLeaves);
        Assert.Contains("L3", innerLeaves);
        Assert.DoesNotContain("L1", innerLeaves);
        Assert.Empty(tree.LeafIdsUnderSplit("MISSING"));

        // StructurallyEqual checks ID, axis, ratio tolerance, and recursive structure
        var sameRatio = tree.UpdatingSplitRatio("S-INNER", 0.6 + 1e-12);
        Assert.True(SplitNode.StructurallyEqual(tree, sameRatio));

        var diffRatio = tree.UpdatingSplitRatio("S-INNER", 0.7);
        Assert.False(SplitNode.StructurallyEqual(tree, diffRatio));
        Assert.False(SplitNode.StructurallyEqual(tree, SplitNode.CreateLeaf("L1")));
        Assert.False(SplitNode.StructurallyEqual(tree, null));
        Assert.True(SplitNode.StructurallyEqual(null, null));

        // UpdatingSplitRatio ignores NaN and snaps cleanly when snapStep provided
        var nanAttempt = tree.UpdatingSplitRatio("S-ROOT", double.NaN);
        Assert.True(SplitNode.StructurallyEqual(tree, nanAttempt));

        var snapped = tree.UpdatingSplitRatio("S-ROOT", 0.33, minRatio: 0.1, snapStep: 0.05);
        Assert.Equal(0.35, snapped.FindSplitInfo("S-ROOT")!.Value.Ratio, 5);
    }

    [Fact]
    public void StarterMosaicTrees_UltrawideBentoAndDashboardResolveExpectedCounts()
    {
        var bento = GridLayout.Mosaic("Ultrawide Bento", SplitNode.UltrawideBento(), outerMargin: 0, cellGap: 0);
        var (bentoTiles, bentoDivs) = FrameCalculator.MosaicGeometry(bento, Bounds);
        Assert.Equal(5, bentoTiles.Count);
        Assert.Equal(4, bentoDivs.Count);

        var dash = GridLayout.Mosaic("Dashboard 1 + 3", SplitNode.DashboardOnePlusThree(), outerMargin: 0, cellGap: 0);
        var (dashTiles, dashDivs) = FrameCalculator.MosaicGeometry(dash, Bounds);
        Assert.Equal(4, dashTiles.Count);
        Assert.Equal(3, dashDivs.Count);
    }
}
