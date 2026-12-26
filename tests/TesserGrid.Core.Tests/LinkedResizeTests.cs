using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class LinkedResizeTests
{
    private static readonly GridRect Bounds = new(0, 0, 1000, 1000);

    [Fact]
    public void IsAnchoredEdgeResize_DistinguishesResizeFromPureMove()
    {
        var initial = new GridRect(0, 0, 500, 1000);
        // Pure drag move (same size, both edges shifted)
        Assert.False(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(40, 20, 500, 1000)));
        // Anchored right-edge resize (left stayed 0, right moved to 600)
        Assert.True(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(0, 0, 600, 1000)));
    }

    [Fact]
    public void ApplyTargetResize_RegularGridShiftsSharedDividerAndFlagsNeighbor()
    {
        var layout = GridLayout.Uniform("1x2", 1, 2, outerMargin: 0, cellGap: 0);
        var leftTarget = SnapTarget.FromRegular(CellSpan.Single(0, 0));
        var rightTarget = SnapTarget.FromRegular(CellSpan.Single(0, 1));
        var initialFrame = FrameCalculator.RectForTarget(leftTarget, layout, Bounds);

        var liveFrame = new GridRect(0, 0, 650, 1000);
        var result = LinkedResizeCalculator.ApplyTargetResize(initialFrame, liveFrame, leftTarget, layout, Bounds);

        Assert.NotNull(result);
        Assert.Equal(0, result!.MovedColumnDivider);
        Assert.Equal(0.65, result.UpdatedLayout.ColumnDividers[0], 3);
        Assert.True(LinkedResizeCalculator.TargetAffectedByResize(rightTarget, result, layout));

        var newRightRect = FrameCalculator.RectForTarget(rightTarget, result.UpdatedLayout, Bounds);
        Assert.Equal(650, newRightRect.X);
        Assert.Equal(350, newRightRect.Width);
    }

    [Fact]
    public void ApplyTargetResize_MosaicUpdatesSplitRatioAndFlagsSiblingTiles()
    {
        var layout = GridLayout.Mosaic("Focus + Stack", SplitNode.FocusAndStack(), outerMargin: 0, cellGap: 0);
        var tiles = FrameCalculator.ResolveTiles(layout, Bounds);
        var focusTarget = tiles[0].Target;
        var topRightTarget = tiles[1].Target;
        var initialFrame = tiles[0].Rect;

        var liveFrame = new GridRect(initialFrame.X, initialFrame.Y, 700, initialFrame.Height);
        var result = LinkedResizeCalculator.ApplyTargetResize(initialFrame, liveFrame, focusTarget, layout, Bounds);

        Assert.NotNull(result);
        Assert.NotEmpty(result!.MovedSplitIds);
        Assert.True(LinkedResizeCalculator.TargetAffectedByResize(topRightTarget, result, layout));
        var rootSplit = Assert.IsType<SplitNode.Split>(result.UpdatedLayout.MosaicRoot);
        Assert.Equal(0.7, rootSplit.Ratio, 2);
    }

    [Fact]
    public void IsAnchoredEdgeResize_HandlesAllEdgesCornersAndRejectsJitterOrMoves()
    {
        var initial = new GridRect(100, 100, 400, 300);

        // Single-edge resizes
        Assert.True(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(50, 100, 450, 300)));  // Left edge
        Assert.True(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(100, 100, 450, 300))); // Right edge
        Assert.True(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(100, 50, 400, 350)));  // Top edge
        Assert.True(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(100, 100, 400, 350))); // Bottom edge

        // Corner resize (right + bottom anchored at top-left)
        Assert.True(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(100, 100, 460, 360)));

        // Below MinEdgeDelta (2px) -> rejected
        Assert.False(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(100, 100, 402, 300)));

        // Pure vertical move -> rejected
        Assert.False(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(100, 140, 400, 300)));

        // Both horizontal edges moved > AnchoredEdgeTolerance while resizing vertically -> rejected
        Assert.False(LinkedResizeCalculator.IsAnchoredEdgeResize(initial, new GridRect(130, 100, 400, 350)));
    }

    [Fact]
    public void ApplyTargetResize_RegularLeftTopBottomOuterEdgesAndTargetAffected()
    {
        var layout = GridLayout.Uniform("2x3", 2, 3, outerMargin: 0, cellGap: 0);
        var centerBottom = SnapTarget.FromRegular(CellSpan.Single(1, 1));
        var initialFrame = FrameCalculator.RectForTarget(centerBottom, layout, Bounds);

        // Drag left edge of (1,1) -> moves column divider 0; drag top edge -> moves row divider 0
        var resized = new GridRect(initialFrame.X - 60, initialFrame.Y - 80, initialFrame.Width + 60, initialFrame.Height + 80);
        var result = LinkedResizeCalculator.ApplyTargetResize(initialFrame, resized, centerBottom, layout, Bounds);

        Assert.NotNull(result);
        Assert.Equal(0, result!.MovedColumnDivider);
        Assert.Equal(0, result.MovedRowDivider);

        // Adjacent tiles are affected; tile (1,2) in right column has ColStart=2 != 1 and RowStart=1 == rowDiv+1 -> affected by row divider
        Assert.True(LinkedResizeCalculator.TargetAffectedByResize(SnapTarget.FromRegular(CellSpan.Single(0, 0)), result, layout));
        Assert.True(LinkedResizeCalculator.TargetAffectedByResize(SnapTarget.FromRegular(CellSpan.Single(1, 0)), result, layout));

        // Column-only resize does NOT affect tile in distant column
        var colOnlyFrame = new GridRect(initialFrame.X - 60, initialFrame.Y, initialFrame.Width + 60, initialFrame.Height);
        var colOnly = LinkedResizeCalculator.ApplyTargetResize(initialFrame, colOnlyFrame, centerBottom, layout, Bounds);
        Assert.NotNull(colOnly);
        Assert.False(LinkedResizeCalculator.TargetAffectedByResize(SnapTarget.FromRegular(CellSpan.Single(0, 2)), colOnly!, layout));
        // Span crossing divider 0 IS affected
        Assert.True(LinkedResizeCalculator.TargetAffectedByResize(SnapTarget.FromRegular(new CellSpan(0, 0, 0, 2)), colOnly!, layout));

        // Dragging outer right edge of rightmost tile (0,2) has no divider to move -> returns null
        var rightTile = SnapTarget.FromRegular(CellSpan.Single(0, 2));
        var rightFrame = FrameCalculator.RectForTarget(rightTile, layout, Bounds);
        var outerResize = new GridRect(rightFrame.X, rightFrame.Y, rightFrame.Width + 50, rightFrame.Height);
        Assert.Null(LinkedResizeCalculator.ApplyTargetResize(rightFrame, outerResize, rightTile, layout, Bounds));
    }

    [Fact]
    public void ApplyTargetResize_MosaicMatchesOwningSplitWhenSiblingSubtreeHasAlignedDivider()
    {
        // UltrawideBento has a 0.5 row split in BOTH the left column and the right column at y = 500
        var layout = GridLayout.Mosaic("Ultrawide Bento", SplitNode.UltrawideBento(), outerMargin: 0, cellGap: 0);
        var tiles = FrameCalculator.ResolveTiles(layout, Bounds);

        // Tile 3 is top-right (index 3), tile 4 is bottom-right (index 4)
        var topRight = tiles[3];
        var bottomRight = tiles[4];
        var topLeft = tiles[0];

        // Drag bottom edge of top-right tile from y=500 down to y=650
        var liveFrame = new GridRect(topRight.Rect.X, topRight.Rect.Y, topRight.Rect.Width, topRight.Rect.Height + 150);
        var result = LinkedResizeCalculator.ApplyTargetResize(topRight.Rect, liveFrame, topRight.Target, layout, Bounds);

        Assert.NotNull(result);
        Assert.Single(result!.MovedSplitIds);
        Assert.True(LinkedResizeCalculator.TargetAffectedByResize(bottomRight.Target, result, layout));
        Assert.False(LinkedResizeCalculator.TargetAffectedByResize(topLeft.Target, result, layout));

        // Left column tiles must remain untouched at height 500, while right-column tiles resized to 650/350
        var updatedTiles = FrameCalculator.ResolveTiles(result.UpdatedLayout, Bounds);
        Assert.Equal(500, updatedTiles[0].Rect.Height);
        Assert.Equal(650, updatedTiles[3].Rect.Height);
        Assert.Equal(350, updatedTiles[4].Rect.Height);
    }
}
