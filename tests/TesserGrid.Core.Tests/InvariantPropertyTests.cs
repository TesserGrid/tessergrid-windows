using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using TesserGrid.Core.Persistence;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class InvariantPropertyTests
{
    private static GridRect NextContainer(Random rng, int minWidth = 1200, int minHeight = 900)
    {
        // Include negative multi-monitor coordinates (left/above primary) as well as positive coordinates
        var x = rng.Next(-3840, 3841);
        var y = rng.Next(-2160, 2161);
        var w = rng.Next(minWidth, 3841);
        var h = rng.Next(minHeight, 2161);
        return new GridRect(x, y, w, h);
    }

    private static GridLayout NextRegularLayout(Random rng, int maxCols = 6, int maxRows = 5)
    {
        var cols = rng.Next(1, maxCols + 1);
        var rows = rng.Next(1, maxRows + 1);
        var margin = rng.Next(0, 21);
        var gap = rng.Next(0, 13);

        if (rng.Next(2) == 0)
        {
            return GridLayout.Uniform($"Reg-{rows}x{cols}", rows, cols, outerMargin: margin, cellGap: gap);
        }

        var rawCols = Enumerable.Range(0, cols - 1).Select(_ => rng.NextDouble()).ToArray();
        var rawRows = Enumerable.Range(0, rows - 1).Select(_ => rng.NextDouble()).ToArray();
        return new GridLayout(null, $"RandReg-{rows}x{cols}", rawCols, rawRows, outerMargin: margin, cellGap: gap, minTrackFraction: 0.12);
    }

    private static SplitNode NextMosaicTree(Random rng, int depth, int maxDepth)
    {
        if (depth >= maxDepth || (depth > 0 && rng.NextDouble() < 0.35))
        {
            return SplitNode.CreateLeaf();
        }

        var axis = rng.Next(2) == 0 ? TrackAxis.Column : TrackAxis.Row;
        var ratio = 0.35 + rng.NextDouble() * 0.30; // [0.35, 0.65] guarantees well-sized tiles even at maxDepth 3
        return SplitNode.CreateSplit(
            axis,
            ratio,
            NextMosaicTree(rng, depth + 1, maxDepth),
            NextMosaicTree(rng, depth + 1, maxDepth));
    }

    private static GridLayout NextMosaicLayout(Random rng, int maxDepth = 3)
    {
        var root = NextMosaicTree(rng, 0, maxDepth);
        var margin = rng.Next(0, 21);
        var gap = rng.Next(0, 13);
        return GridLayout.Mosaic("RandMosaic", root, outerMargin: margin, cellGap: gap);
    }

    private static void AssertTileGeometryInvariants(GridLayout layout, GridRect container)
    {
        var usable = FrameCalculator.UsableBounds(layout, container);
        var tiles = FrameCalculator.ResolveTiles(layout, container);
        Assert.Equal(layout.TileCount, tiles.Count);

        for (var i = 0; i < tiles.Count; i++)
        {
            var r = tiles[i].Rect;
            Assert.True(double.IsFinite(r.X) && double.IsFinite(r.Y));
            Assert.True(double.IsFinite(r.Width) && double.IsFinite(r.Height));
            Assert.True(r.Width >= 1.0);
            Assert.True(r.Height >= 1.0);
            Assert.True(r.MinX >= usable.MinX);
            Assert.True(r.MinY >= usable.MinY);
            Assert.True(r.MaxX <= usable.MaxX);
            Assert.True(r.MaxY <= usable.MaxY);

            for (var j = i + 1; j < tiles.Count; j++)
            {
                Assert.Null(r.Intersect(tiles[j].Rect));
            }
        }
    }

    [Fact]
    public void RegularGrids_AllTilesStayInsideUsableBoundsHavePositiveSizeAndNeverOverlap()
    {
        var rng = new Random(42);
        for (var i = 0; i < 120; i++)
        {
            var container = NextContainer(rng);
            var layout = NextRegularLayout(rng);
            AssertTileGeometryInvariants(layout, container);
        }
    }

    [Fact]
    public void MosaicGrids_AllTilesStayInsideUsableBoundsHavePositiveSizeAndNeverOverlap()
    {
        var rng = new Random(1337);
        for (var i = 0; i < 120; i++)
        {
            var container = NextContainer(rng);
            var layout = NextMosaicLayout(rng, maxDepth: 3);
            AssertTileGeometryInvariants(layout, container);
        }
    }

    [Fact]
    public void NearestTarget_RoundTripsSingleTilesAndSpansOnRegularAndMosaicGrids()
    {
        var rng = new Random(2026);

        // Regular grids: single tiles + random multi-cell spans
        for (var i = 0; i < 60; i++)
        {
            var container = NextContainer(rng);
            var layout = NextRegularLayout(rng);
            var tiles = FrameCalculator.ResolveTiles(layout, container);

            foreach (var tile in tiles)
            {
                var rect = FrameCalculator.RectForTarget(tile.Target, layout, container);
                var roundTripped = FrameCalculator.NearestTarget(rect, layout, container);
                Assert.Equal(tile.Target, roundTripped);
            }

            for (var s = 0; s < 5; s++)
            {
                var r1 = rng.Next(layout.RowCount);
                var r2 = rng.Next(layout.RowCount);
                var c1 = rng.Next(layout.ColumnCount);
                var c2 = rng.Next(layout.ColumnCount);
                var spanTarget = SnapTarget.FromRegular(new CellSpan(r1, r2, c1, c2));
                var rect = FrameCalculator.RectForTarget(spanTarget, layout, container);
                var roundTripped = FrameCalculator.NearestTarget(rect, layout, container);
                Assert.Equal(spanTarget, roundTripped);
            }
        }

        // Mosaic grids: single tiles + every subtree split span + full grid
        for (var i = 0; i < 60; i++)
        {
            var container = NextContainer(rng);
            var layout = NextMosaicLayout(rng, maxDepth: 3);
            var tiles = FrameCalculator.ResolveTiles(layout, container);

            foreach (var tile in tiles)
            {
                var rect = FrameCalculator.RectForTarget(tile.Target, layout, container);
                var roundTripped = FrameCalculator.NearestTarget(rect, layout, container);
                Assert.Equal(tile.Target, roundTripped);
            }

            foreach (var splitId in layout.MosaicRoot!.GetSplitIds())
            {
                var subTarget = SnapTarget.FromMosaic(layout.MosaicRoot.LeafIdsUnderSplit(splitId));
                var rect = FrameCalculator.RectForTarget(subTarget, layout, container);
                var roundTripped = FrameCalculator.NearestTarget(rect, layout, container);
                Assert.Equal(subTarget, roundTripped);
            }

            var fullRect = FrameCalculator.RectForTarget(layout.FullGridTarget, layout, container);
            Assert.Equal(layout.FullGridTarget, FrameCalculator.NearestTarget(fullRect, layout, container));
        }
    }

    [Fact]
    public void MoveDivider_WithExtremeAndArbitraryValues_PreservesStrictAscendingOrderAndMinTrackFraction()
    {
        var rng = new Random(9001);
        double[] extremeValues = [-10.0, -1.0, 0.0, 0.001, 0.5, 0.999, 1.0, 10.0, double.NegativeInfinity, double.PositiveInfinity, double.NaN];
        double?[] snapSteps = [null, 0.01, 0.05, 0.1];

        // Regular grids
        for (var i = 0; i < 80; i++)
        {
            var layout = NextRegularLayout(rng);
            foreach (var axis in new[] { TrackAxis.Column, TrackAxis.Row })
            {
                var divCount = layout.DividersForAxis(axis).Count;
                for (var idx = 0; idx < divCount; idx++)
                {
                    var proposed = extremeValues[rng.Next(extremeValues.Length)];
                    var snap = snapSteps[rng.Next(snapSteps.Length)];
                    var moved = layout.MoveDivider(axis, idx, proposed, snap);

                    if (double.IsNaN(proposed))
                    {
                        Assert.Null(moved);
                        continue;
                    }

                    Assert.NotNull(moved);
                    var nextLayout = moved!.Value.Layout;
                    var nextDivs = nextLayout.DividersForAxis(axis);
                    Assert.Equal(divCount, nextDivs.Count);

                    var prev = 0.0;
                    foreach (var d in nextDivs)
                    {
                        Assert.True(double.IsFinite(d));
                        Assert.True(d > prev);
                        Assert.True(d - prev >= nextLayout.MinTrackFraction - 1e-6);
                        prev = d;
                    }
                    Assert.True(1.0 - prev >= nextLayout.MinTrackFraction - 1e-6);
                }
            }
        }

        // Mosaic grids
        for (var i = 0; i < 80; i++)
        {
            var layout = NextMosaicLayout(rng, maxDepth: 3);
            var minRatio = Math.Max(layout.MinTrackFraction, 0.10);
            foreach (var splitId in layout.MosaicRoot!.GetSplitIds())
            {
                var proposed = extremeValues[rng.Next(extremeValues.Length)];
                var snap = snapSteps[rng.Next(snapSteps.Length)];
                var updated = layout.MoveMosaicDivider(splitId, proposed, snap);
                Assert.NotNull(updated);

                var info = updated!.MosaicRoot!.FindSplitInfo(splitId);
                Assert.NotNull(info);
                Assert.True(double.IsFinite(info!.Value.Ratio));
                Assert.InRange(info.Value.Ratio, minRatio - 1e-6, 1.0 - minRatio + 1e-6);
            }
        }
    }

    [Fact]
    public void LinkedResize_NeverViolatesLayoutInvariantsOrProducesNaNOrNegativeRects()
    {
        var rng = new Random(777);

        for (var i = 0; i < 80; i++)
        {
            var container = NextContainer(rng);
            var regular = NextRegularLayout(rng);
            VerifyRandomLinkedResize(rng, regular, container);

            var mosaic = NextMosaicLayout(rng, maxDepth: 3);
            VerifyRandomLinkedResize(rng, mosaic, container);
        }
    }

    private static void VerifyRandomLinkedResize(Random rng, GridLayout layout, GridRect container)
    {
        var tiles = FrameCalculator.ResolveTiles(layout, container);
        var chosen = tiles[rng.Next(tiles.Count)];
        var initial = chosen.Rect;

        // Apply anchored edge resize (including extreme out-of-bounds deltas)
        var deltaX = rng.Next(-2000, 2001);
        var deltaY = rng.Next(-1500, 1501);
        var mode = rng.Next(4);
        var live = mode switch
        {
            0 => new GridRect(initial.X, initial.Y, Math.Max(10, initial.Width + deltaX), initial.Height),
            1 => new GridRect(initial.X + deltaX, initial.Y, Math.Max(10, initial.Width - deltaX), initial.Height),
            2 => new GridRect(initial.X, initial.Y, initial.Width, Math.Max(10, initial.Height + deltaY)),
            _ => new GridRect(initial.X, initial.Y + deltaY, initial.Width, Math.Max(10, initial.Height - deltaY)),
        };

        var result = LinkedResizeCalculator.ApplyTargetResize(initial, live, chosen.Target, layout, container);
        if (result is null) return;

        var updated = result.UpdatedLayout;
        if (!updated.IsMosaic)
        {
            foreach (var axis in new[] { TrackAxis.Column, TrackAxis.Row })
            {
                var prev = 0.0;
                foreach (var d in updated.DividersForAxis(axis))
                {
                    Assert.True(double.IsFinite(d));
                    Assert.True(d > prev);
                    Assert.True(d - prev >= updated.MinTrackFraction - 1e-6);
                    prev = d;
                }
                Assert.True(1.0 - prev >= updated.MinTrackFraction - 1e-6);
            }
        }
        else
        {
            foreach (var splitId in updated.MosaicRoot!.GetSplitIds())
            {
                var info = updated.MosaicRoot.FindSplitInfo(splitId);
                Assert.NotNull(info);
                Assert.True(double.IsFinite(info!.Value.Ratio));
                Assert.InRange(info.Value.Ratio, 0.05, 0.95);
            }
        }

        foreach (var tile in FrameCalculator.ResolveTiles(updated, container))
        {
            Assert.True(double.IsFinite(tile.Rect.X) && double.IsFinite(tile.Rect.Y));
            Assert.True(double.IsFinite(tile.Rect.Width) && double.IsFinite(tile.Rect.Height));
            Assert.True(tile.Rect.Width >= 1.0);
            Assert.True(tile.Rect.Height >= 1.0);
        }
    }

    [Fact]
    public void AllStarterPresets_RoundTripCleanlyThroughExportImportMosaicEqualizeAndWorkspaceState()
    {
        var starters = GridLayout.StarterPresets();
        var bounds = new GridRect(-1920, 0, 1920, 1040);

        // 1. Export -> Import round-trip
        var exportJson = PresetSerializer.ExportLayoutsJson(starters);
        var imported = PresetSerializer.ImportLayoutsJson(exportJson);
        Assert.Equal(starters.Count, imported.Count);

        var collected = new List<GridLayout>();
        for (var i = 0; i < starters.Count; i++)
        {
            var original = starters[i];
            var roundTripped = imported[i];
            Assert.True(GridLayout.LayoutsEqual(original, roundTripped));
            AssertTileGeometryInvariants(roundTripped, bounds);

            // 2. ConvertedToMosaic -> geometry invariants
            var asMosaic = roundTripped.ConvertedToMosaic();
            Assert.True(asMosaic.IsMosaic);
            Assert.Equal(original.TileCount, asMosaic.TileCount);
            AssertTileGeometryInvariants(asMosaic, bounds);

            // 3. Equalize -> geometry invariants
            var equalized = asMosaic.Equalize();
            AssertTileGeometryInvariants(equalized, bounds);

            var eqOriginal = original.Equalize();
            AssertTileGeometryInvariants(eqOriginal, bounds);

            collected.Add(original);
            collected.Add(equalized with { Id = $"{original.Id}-MOSAIC-EQ" });
        }

        // 4. WorkspaceState Serialize -> Parse round-trip
        var state = WorkspaceState.Create(layouts: collected, defaultLayoutId: collected[0].Id);
        var stateJson = PresetSerializer.SerializeWorkspaceStateJson(state);
        var parsedState = PresetSerializer.ParseWorkspaceStateJson(stateJson);

        Assert.Equal(collected.Count, parsedState.Layouts.Count);
        for (var i = 0; i < collected.Count; i++)
        {
            Assert.True(GridLayout.LayoutsEqual(collected[i], parsedState.Layouts[i]));
        }
    }
}
