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

        Assert.Single(session.UndoStack);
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

    [Fact]
    public void UndoHistory_EnforcesMax50DepthAndClearsRedoOnNewDiscreteEdit()
    {
        var (session, _, _, _) = CreateSession();

        for (var i = 0; i < 55; i++)
        {
            Assert.True(session.SetName($"Grid {i}"));
        }

        Assert.Equal(GridEditorSession.MaxUndoDepth, session.UndoStack.Count);
        Assert.Equal("Grid 54", session.DraftLayout.Name);

        // Undo all 50 retained snapshots (oldest 5 edits evicted -> stops at "Grid 4")
        var undoCount = 0;
        while (session.Undo()) undoCount++;
        Assert.Equal(50, undoCount);
        Assert.Equal("Grid 4", session.DraftLayout.Name);
        Assert.False(session.CanUndo);
        Assert.Equal(50, session.RedoStack.Count);

        // Redo 2 steps then perform a new discrete edit -> redo stack cleared
        Assert.True(session.Redo());
        Assert.True(session.Redo());
        Assert.Equal("Grid 6", session.DraftLayout.Name);
        Assert.True(session.CanRedo);

        Assert.True(session.SetWindowGap(16));
        Assert.False(session.CanRedo);
        Assert.Empty(session.RedoStack);
    }

    [Fact]
    public void ContinuousEdits_CoalesceGapMarginNameAndMosaicDragAndUndoWhileOpen()
    {
        var (session, _, _, _) = CreateSession();

        // Gap slider continuous edit -> Undo while still open reverts cleanly without EndContinuousEdit
        var originalGap = session.DraftLayout.CellGap;
        Assert.True(session.SetWindowGap(12, continuous: true));
        Assert.True(session.SetWindowGap(24, continuous: true));
        Assert.True(session.CanUndo);
        Assert.Empty(session.UndoStack); // Still pending continuous snapshot
        Assert.True(session.Undo());
        Assert.Equal(originalGap, session.DraftLayout.CellGap);
        Assert.True(session.CanRedo);
        Assert.True(session.Redo());
        Assert.Equal(24, session.DraftLayout.CellGap);

        // Margin slider coalescing
        var undoBeforeMargin = session.UndoStack.Count;
        Assert.True(session.SetOuterMargin(14, continuous: true));
        Assert.True(session.SetOuterMargin(20, continuous: true));
        Assert.False(session.SetOuterMargin(double.NaN, continuous: true));
        session.EndContinuousEdit();
        Assert.Equal(undoBeforeMargin + 1, session.UndoStack.Count);

        // Name continuous coalescing
        var undoBeforeName = session.UndoStack.Count;
        Assert.True(session.SetName("M", continuous: true));
        Assert.True(session.SetName("My", continuous: true));
        Assert.True(session.SetName("My Layout", continuous: true));
        session.EndContinuousEdit();
        Assert.Equal(undoBeforeName + 1, session.UndoStack.Count);

        // Mosaic divider drag coalescing + active divider state
        var mosaic = session.AllLayouts.First(l => l.IsMosaic);
        Assert.True(session.SelectPreset(mosaic.Id));
        var (_, dividers) = FrameCalculator.MosaicGeometry(session.DraftLayout, PrimaryDisplay.WorkArea);
        var rootDiv = dividers[0];

        Assert.True(session.DragMosaicDivider(rootDiv, 700, snapStep: 0.05));
        Assert.True(session.DragMosaicDivider(rootDiv, 800, snapStep: 0.05));
        Assert.True(session.IsDraggingAnyDivider);
        Assert.True(session.IsShiftSnapActive);
        Assert.IsType<EditorDividerRef.Mosaic>(session.ActiveDivider);
        session.EndDividerDrag();

        Assert.False(session.IsDraggingAnyDivider);
        Assert.False(session.IsShiftSnapActive);
        Assert.Single(session.UndoStack);
    }

    [Fact]
    public void DefaultForking_HandlesCollisionsCustomRenamesAndBlankNameFallback()
    {
        var (session, _, savedOnly, _) = CreateSession();
        var defaultRegularId = session.AllLayouts[0].Id;

        // First fork of "2 × 4 Default" -> "2 × 4 Default Custom"
        session.SetWindowGap(12);
        var fork1 = session.SaveCurrentDraftInPlace();
        Assert.False(fork1.IsDefault);
        Assert.Equal("2 × 4 Default Custom", fork1.Name);

        // Second fork collides with existing -> "2 × 4 Default Custom 2"
        Assert.True(session.SelectPreset(defaultRegularId));
        session.SetWindowGap(16);
        var fork2 = session.SaveCurrentDraftInPlace();
        Assert.Equal("2 × 4 Default Custom 2", fork2.Name);

        // Custom rename on default preset is preserved without appending " Custom"
        Assert.True(session.SelectPreset(defaultRegularId));
        session.SetName("Studio Split");
        var fork3 = session.SaveCurrentDraftInPlace();
        Assert.False(fork3.IsDefault);
        Assert.Equal("Studio Split", fork3.Name);

        // Blank/whitespace name falls back to "Custom Grid" (regular) or "Custom Mosaic" (mosaic)
        Assert.True(session.SelectPreset(defaultRegularId));
        session.SetName("   ");
        var fork4 = session.SaveCurrentDraftInPlace();
        Assert.Equal("Custom Grid", fork4.Name);

        var defaultMosaic = session.AllLayouts.First(l => l.IsDefault && l.IsMosaic);
        Assert.True(session.SelectPreset(defaultMosaic.Id));
        session.SetName("   ");
        var fork5 = session.SaveCurrentDraftInPlace();
        Assert.Equal("Custom Mosaic", fork5.Name);
        Assert.Equal(5, savedOnly.Count);
    }

    [Fact]
    public void PendingUnsavedAction_HandlesAllFourActionsSaveDiscardCancelAndSummaries()
    {
        var secondary = new DisplayInfo("DISPLAY2", "Primary", false, new GridRect(1920, 0, 1920, 1080), new GridRect(1920, 0, 1920, 1040));
        var layouts = GridLayout.StarterPresets();
        var selectedDisplays = new List<DisplayInfo>();
        var created = new List<GridLayout>();
        var savedAndApplied = new List<GridLayout>();
        var savedOnly = new List<GridLayout>();
        var cancelCount = 0;

        var session = new GridEditorSession(
            [PrimaryDisplay, secondary],
            PrimaryDisplay,
            "Desktop 1",
            layouts,
            layouts[0],
            new GridEditorSessionCallbacks
            {
                OnSelectDisplay = d => selectedDisplays.Add(d),
                OnSaveAndApply = (l, _) => savedAndApplied.Add(l),
                OnSaveLayoutOnly = (l, _) => savedOnly.Add(l),
                OnCreateLayout = (l, _) => created.Add(l),
                OnDeleteLayout = _ => true,
                OnResetAllLayouts = () => GridLayout.StarterPresets(),
                OnCancel = () => cancelCount++,
            });

        // 1. SelectPreset: CancelPendingAction clears prompt without switching
        session.SetWindowGap(14);
        session.RequestSelectPreset(layouts[1].Id);
        var sp = Assert.IsType<PendingUnsavedAction.SelectPreset>(session.PendingAction);
        var spSummary = session.GetPendingActionSummary(sp);
        Assert.Equal("Save & Switch", spSummary.SaveButtonTitle);
        Assert.Equal("Discard & Switch", spSummary.DiscardButtonTitle);
        session.CancelPendingAction();
        Assert.Null(session.PendingAction);
        Assert.Equal(layouts[0].Id, session.DraftLayout.Id);

        // SelectPreset: Discard switches without saving
        session.RequestSelectPreset(layouts[1].Id);
        session.ConfirmPendingAction(saveFirst: false);
        Assert.Empty(savedOnly);
        Assert.Equal(layouts[1].Id, session.DraftLayout.Id);

        // 2. SelectDisplay: Save triggers OnSaveLayoutOnly + OnSelectDisplay
        session.SetWindowGap(18);
        session.RequestSelectDisplay(secondary);
        var sd = Assert.IsType<PendingUnsavedAction.SelectDisplay>(session.PendingAction);
        var sdSummary = session.GetPendingActionSummary(sd);
        Assert.Contains("Primary (2)", sdSummary.Message);
        session.ConfirmPendingAction(saveFirst: true);
        Assert.Single(savedOnly);
        Assert.Single(selectedDisplays);
        Assert.Equal(secondary.Id, selectedDisplays[0].Id);

        // SelectDisplay: Discard skips saving
        session.SetOuterMargin(20);
        session.RequestSelectDisplay(secondary);
        session.ConfirmPendingAction(saveFirst: false);
        Assert.Single(savedOnly);
        Assert.Equal(2, selectedDisplays.Count);

        // 3. CreateNewPreset: Save & Create vs Discard & Create
        session.SetName("   ");
        session.RequestCreateNewPreset(NewLayoutTemplate.MosaicSingleTile);
        var cn = Assert.IsType<PendingUnsavedAction.CreateNewPreset>(session.PendingAction);
        var cnSummary = session.GetPendingActionSummary(cn);
        Assert.Equal("Unsaved Grid Changes", cnSummary.Title);
        Assert.Equal("Save & Create", cnSummary.SaveButtonTitle);
        session.ConfirmPendingAction(saveFirst: false);
        Assert.Single(created);
        Assert.True(created[0].IsMosaic);

        // 4. CancelEditor: Save & Close vs Discard & Close
        session.SetWindowGap(22);
        session.RequestCancel();
        var ce = Assert.IsType<PendingUnsavedAction.CancelEditor>(session.PendingAction);
        var ceSummary = session.GetPendingActionSummary(ce);
        Assert.Equal("Save & Close", ceSummary.SaveButtonTitle);
        session.ConfirmPendingAction(saveFirst: true);
        Assert.Single(savedAndApplied);

        session.SetWindowGap(26);
        session.RequestCancel();
        session.ConfirmPendingAction(saveFirst: false);
        Assert.Equal(1, cancelCount);
    }

    [Fact]
    public void PresetLifecycleSyncLoadDuplicateDeleteReset_WorkCorrectly()
    {
        var secondary = new DisplayInfo("DISPLAY2", "Side", false, new GridRect(1920, 0, 1920, 1080), new GridRect(1920, 0, 1920, 1040));
        var deletedIds = new List<string>();
        var layouts = GridLayout.StarterPresets();

        var session = new GridEditorSession(
            [PrimaryDisplay, secondary],
            PrimaryDisplay,
            "Desktop 1",
            layouts,
            layouts[0],
            new GridEditorSessionCallbacks
            {
                OnSelectDisplay = _ => { },
                OnSaveAndApply = (_, _) => { },
                OnCreateLayout = (_, _) => { },
                OnDeleteLayout = id => { deletedIds.Add(id); return true; },
                OnResetAllLayouts = () => GridLayout.StarterPresets(),
                OnCancel = () => { },
            });

        // Duplicate twice -> unique names
        var dup1 = session.DuplicateCurrentPreset();
        Assert.False(dup1.IsDefault);
        Assert.Equal("2 × 4 Default Copy", dup1.Name);

        Assert.True(session.SelectPreset(layouts[0].Id));
        var dup2 = session.DuplicateCurrentPreset();
        Assert.Equal("2 × 4 Default Copy 2", dup2.Name);

        // Delete current preset succeeds when > 1 layouts exist
        Assert.True(session.CanDeleteCurrentLayout);
        Assert.True(session.DeleteCurrentPreset());
        Assert.Single(deletedIds);
        Assert.Equal(dup2.Id, deletedIds[0]);

        // LoadDisplay switches display & resets history
        session.SetWindowGap(20);
        session.LoadDisplay(secondary, layouts[2], "Desktop 2");
        Assert.Equal(secondary.Id, session.TargetDisplay.Id);
        Assert.Equal("Desktop 2", session.WorkspaceLabel);
        Assert.False(session.HasUnsavedChanges);
        Assert.Empty(session.UndoStack);

        // SyncExternalSelection with single remaining layout refuses deletion
        var lone = GridLayout.Uniform("Only Layout", 1, 2);
        session.SyncExternalSelection(lone, [lone]);
        Assert.Single(session.AllLayouts);
        Assert.False(session.CanDeleteCurrentLayout);
        Assert.False(session.DeleteCurrentPreset());

        // ResetAllLayouts restores all 7 starter presets
        session.ResetAllLayouts();
        Assert.Equal(7, session.AllLayouts.Count);
        Assert.Equal(7, session.DefaultLayouts.Count);
        Assert.Empty(session.CustomLayouts);
    }

    [Fact]
    public void MosaicKeyboardNavigationAndAdjacentTileHighlightHelpers_WorkAcrossBothGridKinds()
    {
        var (session, _, _, _) = CreateSession();

        // Regular grid adjacent cell highlight
        Assert.False(session.IsCellAdjacentToActiveDivider(0, 0));
        session.ActiveDivider = new EditorDividerRef.Regular(TrackAxis.Column, 1);
        Assert.False(session.IsCellAdjacentToActiveDivider(0, 0));
        Assert.True(session.IsCellAdjacentToActiveDivider(0, 1));
        Assert.True(session.IsCellAdjacentToActiveDivider(1, 2));
        Assert.False(session.IsCellAdjacentToActiveDivider(0, 3));

        session.ActiveDivider = new EditorDividerRef.Regular(TrackAxis.Row, 0);
        Assert.True(session.IsCellAdjacentToActiveDivider(0, 3));
        Assert.True(session.IsCellAdjacentToActiveDivider(1, 0));

        // Switch to Focus + Stack mosaic (root Column split at 0.62, nested Row split at 0.50)
        var focus = session.AllLayouts.First(l => l.Name == "Focus + Stack");
        Assert.True(session.SelectPreset(focus.Id));
        var splitIds = session.DraftLayout.MosaicRoot!.GetSplitIds();
        var leafIds = session.DraftLayout.MosaicRoot!.GetLeafIds();
        Assert.Equal(2, splitIds.Count);

        // Adjacent mosaic tile highlight for nested right-column row split -> leaves 1 & 2, NOT leaf 0
        session.ActiveDivider = new EditorDividerRef.Mosaic(splitIds[1]);
        Assert.False(session.IsMosaicTileAdjacentToActiveDivider(leafIds[0]));
        Assert.True(session.IsMosaicTileAdjacentToActiveDivider(leafIds[1]));
        Assert.True(session.IsMosaicTileAdjacentToActiveDivider(leafIds[2]));

        // Tab cycling forward & backward across mosaic dividers
        var d0 = Assert.IsType<EditorDividerRef.Mosaic>(session.CycleFocusedDivider(1));
        Assert.Equal(splitIds[0], d0.SplitId);

        // Coarse nudge (+5%) and fine nudge (-1%) on column split; vertical arrow ignored
        Assert.False(session.NudgeFocusedDivider(GridDirection.Up));
        Assert.True(session.NudgeFocusedDivider(GridDirection.Right, finePrecision: false));
        Assert.Equal(0.67, session.DraftLayout.MosaicRoot!.FindSplitInfo(splitIds[0])!.Value.Ratio, 5);
        Assert.True(session.NudgeFocusedDivider(GridDirection.Left, finePrecision: true));
        Assert.Equal(0.66, session.DraftLayout.MosaicRoot!.FindSplitInfo(splitIds[0])!.Value.Ratio, 5);

        // Tab to second (Row) divider and nudge Down / Up; horizontal arrow ignored; RemoveFocusedDivider refused
        var d1 = Assert.IsType<EditorDividerRef.Mosaic>(session.CycleFocusedDivider(1));
        Assert.Equal(splitIds[1], d1.SplitId);
        Assert.False(session.NudgeFocusedDivider(GridDirection.Left));
        Assert.True(session.NudgeFocusedDivider(GridDirection.Down, finePrecision: false));
        Assert.Equal(0.55, session.DraftLayout.MosaicRoot!.FindSplitInfo(splitIds[1])!.Value.Ratio, 5);
        Assert.False(session.RemoveFocusedDivider());

        // Shift+Tab cycles backward to d0
        var back = Assert.IsType<EditorDividerRef.Mosaic>(session.CycleFocusedDivider(-1));
        Assert.Equal(splitIds[0], back.SplitId);
    }
}
