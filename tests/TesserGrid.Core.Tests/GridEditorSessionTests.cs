using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using TesserGrid.Core.Runtime;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class GridEditorSessionTests
{
    private static readonly DisplayInfo PrimaryDisplay = new(
        "DISPLAY1",
        "Primary",
        true,
        new GridRect(0, 0, 1920, 1080),
        new GridRect(0, 0, 1920, 1040));

    private static (GridEditorSession Session, List<GridLayout> Saved, List<GridLayout> SavedOnly, bool[] Cancelled)
        CreateSession(GridLayout? initial = null)
    {
        var layouts = GridLayout.StarterPresets();
        var target = initial ?? layouts[0];
        if (!layouts.Any(l => l.Id == target.Id)) layouts.Add(target);

        var saved = new List<GridLayout>();
        var savedOnly = new List<GridLayout>();
        var cancelled = new[] { false };

        var session = new GridEditorSession(
            [PrimaryDisplay],
            PrimaryDisplay,
            "Desktop 1",
            layouts,
            target,
            new GridEditorSessionCallbacks
            {
                OnSelectDisplay = _ => { },
                OnSaveAndApply = (l, _) => saved.Add(l),
                OnSaveLayoutOnly = (l, _) => savedOnly.Add(l),
                OnCreateLayout = (_, _) => { },
                OnDeleteLayout = _ => true,
                OnResetAllLayouts = () => GridLayout.StarterPresets(),
                OnCancel = () => cancelled[0] = true,
            });

        return (session, saved, savedOnly, cancelled);
    }

    [Fact]
    public void ContinuousDragAndSliderEdits_CoalesceIntoSingleUndoStep()
    {
        var (session, _, _, _) = CreateSession();

        session.DragDivider(TrackAxis.Column, 0, 350, PrimaryDisplay.WorkArea);
        session.DragDivider(TrackAxis.Column, 0, 420, PrimaryDisplay.WorkArea);
        session.DragDivider(TrackAxis.Column, 0, 480, PrimaryDisplay.WorkArea);
        session.EndDividerDrag();

        Assert.Equal(1, session.UndoStack.Count);
        Assert.True(session.CanUndo);

        Assert.True(session.Undo());
        Assert.False(session.HasUnsavedChanges);
        Assert.True(session.CanRedo);

        Assert.True(session.Redo());
        Assert.True(session.HasUnsavedChanges);
    }

    [Fact]
    public void EditingDefaultPreset_ForksIntoCustomPresetOnSave()
    {
        var (session, saved, _, _) = CreateSession();
        var originalDefaultId = session.DraftLayout.Id;
        Assert.True(session.DraftLayout.IsDefault);

        Assert.True(session.AddTrack(TrackAxis.Column));
        Assert.True(session.WillForkDefaultOnSave);

        var result = session.SaveAndClose();
        Assert.Single(saved);
        Assert.False(result.IsDefault);
        Assert.NotEqual(originalDefaultId, result.Id);
        Assert.Contains("Custom", result.Name);
    }

    [Fact]
    public void UnsavedChangesGuard_PromptsOnSwitchAndSavesOrDiscards()
    {
        var (session, _, savedOnly, cancelled) = CreateSession();
        var secondId = session.AllLayouts[1].Id;

        session.AddTrack(TrackAxis.Row);
        Assert.True(session.HasUnsavedChanges);

        session.RequestSelectPreset(secondId);
        Assert.IsType<PendingUnsavedAction.SelectPreset>(session.PendingAction);

        session.ConfirmPendingAction(saveFirst: true);
        Assert.Null(session.PendingAction);
        Assert.Single(savedOnly);
        Assert.Equal(secondId, session.DraftLayout.Id);

        // Clean cancel invokes OnCancel immediately
        session.RequestCancel();
        Assert.True(cancelled[0]);
    }

    [Fact]
    public void KeyboardDividerControls_CycleNudgeAndRemove()
    {
        var (session, _, _, _) = CreateSession();
        var initialCols = session.DraftLayout.ColumnCount;

        var first = session.CycleFocusedDivider(1);
        var reg = Assert.IsType<EditorDividerRef.Regular>(first);
        Assert.Equal(TrackAxis.Column, reg.Axis);
        Assert.Equal(0, reg.Index);

        var beforeFrac = session.DraftLayout.ColumnDividers[0];
        Assert.True(session.NudgeFocusedDivider(GridDirection.Right, finePrecision: false));
        Assert.Equal(beforeFrac + 0.05, session.DraftLayout.ColumnDividers[0], 5);

        Assert.True(session.NudgeFocusedDivider(GridDirection.Left, finePrecision: true));
        Assert.Equal(beforeFrac + 0.04, session.DraftLayout.ColumnDividers[0], 5);

        Assert.True(session.RemoveFocusedDivider());
        Assert.Equal(initialCols - 1, session.DraftLayout.ColumnCount);
    }

    [Fact]
    public void ToggleHudPosition_FlipsBetweenBottomAndTop()
    {
        var (session, _, _, _) = CreateSession();
        Assert.False(session.HudAtTop);
        session.ToggleHudPosition();
        Assert.True(session.HudAtTop);
        session.ToggleHudPosition();
        Assert.False(session.HudAtTop);
    }
}
