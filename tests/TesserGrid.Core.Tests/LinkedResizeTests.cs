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
}
