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
}
