using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using TesserGrid.Core.Persistence;
using TesserGrid.Core.Runtime;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class ControllerTests
{
    private sealed class MockPlatformAdapter : IPlatformAdapter
    {
        public List<DisplayInfo> Displays { get; set; } =
        [
            new("DISPLAY1", "Dell UltraSharp", true, new GridRect(0, 0, 1920, 1080), new GridRect(0, 0, 1920, 1040)),
            new("DISPLAY2", "Dell UltraSharp", false, new GridRect(1920, 0, 1920, 1080), new GridRect(1920, 0, 1920, 1040)),
        ];

        public WorkspaceInfo ActiveWorkspace { get; set; } = new("desk-1", 1, "Desktop 1", true);
        public Dictionary<string, WorkspaceInfo> WorkspaceByDisplay { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, GridRect> Frames { get; } = new(StringComparer.Ordinal);
        public ManagedWindowInfo? FocusedWindow { get; set; }
        public List<OverlayState> OverlayHistory { get; } = [];
        public List<(DisplayInfo Display, GridLayout Layout, SnapTarget Target)> SnapFeedbackHistory { get; } = [];
        public List<(string Title, string Subtitle)> Toasts { get; } = [];
        public List<(DisplayInfo Display, string? SpaceId)> EditorToggleCalls { get; } = [];
        public int PersistCount { get; private set; }
        public int HideOverlayCount { get; private set; }
        public bool EditorToggleCalled => EditorToggleCalls.Count > 0;

        public IReadOnlyList<DisplayInfo> GetDisplays() => Displays;
        public WorkspaceInfo? GetActiveWorkspace(string? displayId = null) =>
            displayId is not null && WorkspaceByDisplay.TryGetValue(displayId, out var ws) ? ws : ActiveWorkspace;
        public IReadOnlyList<WorkspaceInfo> GetWorkspaces(string? displayId = null) => [GetActiveWorkspace(displayId) ?? ActiveWorkspace];
        public ManagedWindowInfo? GetFocusedWindow() => FocusedWindow;
        public GridRect? GetWindowFrame(string windowId) => Frames.TryGetValue(windowId, out var r) ? r : null;

        public bool SetWindowFrame(string windowId, GridRect frame, GridRect? constrainBounds = null)
        {
            Frames[windowId] = frame;
            return true;
        }

        public void PersistState(WorkspaceState state) => PersistCount++;
        public void ShowDragOverlay(OverlayState overlay) => OverlayHistory.Add(overlay);
        public void HideOverlay() => HideOverlayCount++;
        public void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target) => SnapFeedbackHistory.Add((display, layout, target));
        public void FlashToast(DisplayInfo display, string title, string subtitle) => Toasts.Add((title, subtitle));
        public void ToggleGridEditor(DisplayInfo display, string? spaceId) => EditorToggleCalls.Add((display, spaceId));
    }

    [Fact]
    public void DisplayHelpers_DisambiguatesIdenticalMonitorNames()
    {
        var d1 = new DisplayInfo("DISPLAY1", "Dell U2723QE", true, new GridRect(0, 0, 1920, 1080), new GridRect(0, 0, 1920, 1040));
        var d2 = new DisplayInfo("DISPLAY2", "Dell U2723QE", false, new GridRect(1920, 0, 1920, 1080), new GridRect(1920, 0, 1920, 1040));
        var displays = new[] { d1, d2 };

        Assert.Equal("Dell U2723QE (1)", DisplayHelpers.DisambiguatedDisplayName(d1, displays));
        Assert.Equal("Dell U2723QE (2)", DisplayHelpers.DisambiguatedDisplayName(d2, displays));
    }

    [Fact]
    public void SnapMoveExpandShrinkCrossDisplayAndUndo_WorksEndToEnd()
    {
        var adapter = new MockPlatformAdapter();
        var win = new ManagedWindowInfo("1001", "code.exe", "VS Code", new GridRect(100, 100, 800, 600));
        adapter.FocusedWindow = win;
        adapter.Frames[win.Id] = win.Frame;

        var ctrl = new TesserGridController(WorkspaceState.InitialDefault(), adapter);

        // Snap to cell (0,0)
        Assert.True(ctrl.SnapFrontWindow(SnapTarget.FromRegular(CellSpan.Single(0, 0)), showFeedback: true));
        var cell00 = adapter.Frames[win.Id];

        // Move right -> cell (0,1)
        Assert.True(ctrl.MoveFrontWindow(GridDirection.Right, showFeedback: true));
        Assert.True(adapter.Frames[win.Id].X > cell00.X);

        // Expand right -> spans columns 1..2
        Assert.True(ctrl.ExpandFrontWindow(GridDirection.Right, showFeedback: true));
        Assert.True(adapter.Frames[win.Id].Width > cell00.Width * 1.5);

        // Move to next display -> X >= 1920
        Assert.True(ctrl.MoveFrontWindowToAdjacentDisplay(1, showFeedback: true));
        Assert.True(adapter.Frames[win.Id].X >= 1920);

        // Undo brings back to display 1
        Assert.True(ctrl.UndoLastSnap(showFeedback: true));
        Assert.True(adapter.Frames[win.Id].X < 1920);
        Assert.Contains(adapter.Toasts, t => t.Title == "Restored Window");
    }

    [Fact]
    public void PrimaryMonitorLayoutChange_DoesNotOverwriteSecondaryMonitorDefault()
    {
        var adapter = new MockPlatformAdapter();
        var state = WorkspaceState.InitialDefault();
        var ctrl = new TesserGridController(state, adapter);

        var secondLayout = state.Layouts[1];
        ctrl.SelectLayout(secondLayout.Id, "DISPLAY1", spaceId: null);

        // DISPLAY1 uses secondLayout, DISPLAY2 still resolves to untouched DefaultLayoutId (Layouts[0])
        Assert.Equal(secondLayout.Id, ctrl.State.ResolveLayoutForWorkspace("DISPLAY1").Id);
        Assert.Equal(state.Layouts[0].Id, ctrl.State.ResolveLayoutForWorkspace("DISPLAY2").Id);
    }

    [Fact]
    public void CycleNextLayout_IsBlockedWhileGridEditorIsOpen()
    {
        var adapter = new MockPlatformAdapter();
        var ctrl = new TesserGridController(WorkspaceState.InitialDefault(), adapter);
        var beforeId = ctrl.ActiveLayoutForDisplay("DISPLAY1").Id;

        ctrl.SetGridEditorOpen(true);
        ctrl.CycleNextLayout(showFeedback: true);
        Assert.Equal(beforeId, ctrl.ActiveLayoutForDisplay("DISPLAY1").Id);

        ctrl.SetGridEditorOpen(false);
        ctrl.CycleNextLayout(showFeedback: true);
        Assert.NotEqual(beforeId, ctrl.ActiveLayoutForDisplay("DISPLAY1").Id);
    }

    [Fact]
    public void LockGridLayout_BlocksLinkedWindowResizing()
    {
        var adapter = new MockPlatformAdapter();
        var state = WorkspaceState.InitialDefault();
        var ctrl = new TesserGridController(state, adapter);
        var layout = ctrl.ActiveLayoutForDisplay("DISPLAY1");
        var display = adapter.Displays[0];

        var win1 = new ManagedWindowInfo("2001", "app1.exe", "App 1", new GridRect(0, 0, 400, 400));
        var win2 = new ManagedWindowInfo("2002", "app2.exe", "App 2", new GridRect(500, 0, 400, 400));
        ctrl.SnapWindow(win1, SnapTarget.FromRegular(CellSpan.Single(0, 0)), layout, display, adapter.ActiveWorkspace.Id);
        ctrl.SnapWindow(win2, SnapTarget.FromRegular(CellSpan.Single(0, 1)), layout, display, adapter.ActiveWorkspace.Id);

        // Lock grid layout
        Assert.True(ctrl.ToggleLockGridLayout(showFeedback: true));
        Assert.True(ctrl.State.Settings.LockGridLayout);

        // Linked resize must be rejected while locked
        Assert.False(ctrl.BeginResizeDrag(win1, new ModifierState()));

        // Unlock and verify linked resize succeeds
        Assert.False(ctrl.ToggleLockGridLayout(showFeedback: true));
        Assert.True(ctrl.BeginResizeDrag(win1, new ModifierState()));
    }

    [Fact]
    public void DragToSnapWithSweep_SpansMultipleTilesAndSnapsOnRelease()
    {
        var adapter = new MockPlatformAdapter();
        var win = new ManagedWindowInfo("3001", "notepad.exe", "Notes", new GridRect(50, 50, 600, 400));
        adapter.Frames[win.Id] = win.Frame;
        var ctrl = new TesserGridController(WorkspaceState.InitialDefault(), adapter);

        Assert.True(ctrl.BeginMoveDrag(win));
        // Hold Shift (default Windows trigger) over cell (0,0)
        ctrl.UpdateMoveDrag(new GridPoint(200, 200), new ModifierState(Shift: true));
        // Hold Shift + Alt (sweep) and drag to cell (0,2)
        ctrl.UpdateMoveDrag(new GridPoint(1100, 200), new ModifierState(Shift: true, Alt: true));

        Assert.True(ctrl.EndMoveDrag(new ModifierState(Shift: true, Alt: true)));
        var snapped = adapter.Frames[win.Id];
        // Spanned 3 columns of 4 on 1920px display (~1420px wide)
        Assert.True(snapped.Width > 1200);
    }

    [Fact]
    public void HandleShortcutAction_DispatchesAll19Actions()
    {
        var adapter = new MockPlatformAdapter();
        var win = new ManagedWindowInfo("win-19", "code.exe", "Editor", new GridRect(50, 50, 400, 300));
        adapter.FocusedWindow = win;
        adapter.Frames[win.Id] = win.Frame;

        var ctrl = new TesserGridController(WorkspaceState.InitialDefault(), adapter);
        var display1 = adapter.Displays[0];
        var layout = ctrl.ActiveLayoutForDisplay(display1.Id);

        // Start at center cell (0,1) in 2x4 grid
        Assert.True(ctrl.SnapFrontWindow(SnapTarget.FromRegular(CellSpan.Single(0, 1))));
        var cell01 = adapter.Frames[win.Id];

        // Move Right -> (0,2), Down -> (1,2), Left -> (1,1), Up -> (0,1)
        ctrl.HandleShortcutAction(ShortcutAction.MoveRight);
        Assert.True(adapter.Frames[win.Id].X > cell01.X);
        ctrl.HandleShortcutAction(ShortcutAction.MoveDown);
        Assert.True(adapter.Frames[win.Id].Y > cell01.Y);
        ctrl.HandleShortcutAction(ShortcutAction.MoveLeft);
        Assert.Equal(cell01.X, adapter.Frames[win.Id].X);
        ctrl.HandleShortcutAction(ShortcutAction.MoveUp);
        Assert.Equal(cell01, adapter.Frames[win.Id]);

        // Expand all 4 directions -> covers rows 0..1, cols 0..2
        ctrl.HandleShortcutAction(ShortcutAction.ExpandRight);
        ctrl.HandleShortcutAction(ShortcutAction.ExpandLeft);
        ctrl.HandleShortcutAction(ShortcutAction.ExpandDown);
        ctrl.HandleShortcutAction(ShortcutAction.ExpandUp);
        var expanded = adapter.Frames[win.Id];
        Assert.Equal(FrameCalculator.RectForSpan(new CellSpan(0, 1, 0, 2), layout, display1.WorkArea), expanded);

        // Shrink all 4 directions
        ctrl.HandleShortcutAction(ShortcutAction.ShrinkLeft);  // drops col 2 -> cols 0..1
        Assert.Equal(FrameCalculator.RectForSpan(new CellSpan(0, 1, 0, 1), layout, display1.WorkArea), adapter.Frames[win.Id]);
        ctrl.HandleShortcutAction(ShortcutAction.ShrinkRight); // drops col 0 -> col 1
        Assert.Equal(FrameCalculator.RectForSpan(new CellSpan(0, 1, 1, 1), layout, display1.WorkArea), adapter.Frames[win.Id]);
        ctrl.HandleShortcutAction(ShortcutAction.ShrinkUp);    // drops row 1 -> row 0
        Assert.Equal(FrameCalculator.RectForSpan(CellSpan.Single(0, 1), layout, display1.WorkArea), adapter.Frames[win.Id]);
        ctrl.HandleShortcutAction(ShortcutAction.ExpandDown);
        ctrl.HandleShortcutAction(ShortcutAction.ShrinkDown);  // drops row 0 -> row 1
        Assert.Equal(FrameCalculator.RectForSpan(CellSpan.Single(1, 1), layout, display1.WorkArea), adapter.Frames[win.Id]);

        // MoveToNextDisplay & MoveToPreviousDisplay
        ctrl.HandleShortcutAction(ShortcutAction.MoveToNextDisplay);
        Assert.True(adapter.Frames[win.Id].X >= 1920);
        ctrl.HandleShortcutAction(ShortcutAction.MoveToPreviousDisplay);
        Assert.True(adapter.Frames[win.Id].X < 1920);

        // SnapFullGrid & UndoLastSnap
        ctrl.HandleShortcutAction(ShortcutAction.SnapFullGrid);
        Assert.Equal(FrameCalculator.UsableBounds(layout, display1.WorkArea), adapter.Frames[win.Id]);
        ctrl.HandleShortcutAction(ShortcutAction.UndoLastSnap);
        Assert.NotEqual(FrameCalculator.UsableBounds(layout, display1.WorkArea), adapter.Frames[win.Id]);

        // ToggleGridEditor, CycleNextLayout, ToggleLockGridLayout
        ctrl.HandleShortcutAction(ShortcutAction.ToggleGridEditor);
        Assert.Single(adapter.EditorToggleCalls);

        var beforeLayoutId = ctrl.ActiveLayoutForDisplay(display1.Id).Id;
        ctrl.HandleShortcutAction(ShortcutAction.CycleNextLayout);
        Assert.NotEqual(beforeLayoutId, ctrl.ActiveLayoutForDisplay(display1.Id).Id);

        Assert.False(ctrl.State.Settings.LockGridLayout);
        ctrl.HandleShortcutAction(ShortcutAction.ToggleLockGridLayout);
        Assert.True(ctrl.State.Settings.LockGridLayout);
    }

    [Fact]
    public void CrossDisplayMove_ProjectsProportionallyBetweenRegularAndMosaicLayouts()
    {
        var adapter = new MockPlatformAdapter();
        adapter.Displays =
        [
            new("DISPLAY1", "Left", true, new GridRect(0, 0, 1920, 1080), new GridRect(0, 0, 1920, 1040)),
            new("DISPLAY2", "Right", false, new GridRect(1920, 0, 2560, 1440), new GridRect(1920, 0, 2560, 1400)),
        ];

        var state = WorkspaceState.InitialDefault();
        var regular = state.Layouts[0]; // 2x4 Default
        var mosaic = state.Layouts.First(l => l.Name == "Focus + Stack");
        state = state
            .AssignLayout(regular.Id, "DISPLAY1")!
            .AssignLayout(mosaic.Id, "DISPLAY2")!;

        var win = new ManagedWindowInfo("cross-1", "app.exe", "App", new GridRect(0, 0, 500, 500));
        adapter.FocusedWindow = win;
        adapter.Frames[win.Id] = win.Frame;
        var ctrl = new TesserGridController(state, adapter);

        // Snap to left half of DISPLAY1 (cols 0..1, rows 0..1)
        Assert.True(ctrl.SnapFrontWindow(SnapTarget.FromRegular(new CellSpan(0, 1, 0, 1))));

        // Move to DISPLAY2 (Mosaic): left half projects onto the large Focus tile (tile 0)
        Assert.True(ctrl.MoveFrontWindowToAdjacentDisplay(1, showFeedback: true));
        var mosaicTiles = FrameCalculator.ResolveTiles(mosaic, adapter.Displays[1].WorkArea);
        Assert.Equal(mosaicTiles[0].Rect, adapter.Frames[win.Id]);

        // Move back to DISPLAY1 (Regular): Focus tile (62% width, full height) projects back onto left/center columns on DISPLAY1
        Assert.True(ctrl.MoveFrontWindowToAdjacentDisplay(-1, showFeedback: true));
        Assert.True(adapter.Frames[win.Id].X < 1920);
        Assert.True(adapter.Frames[win.Id].Height >= 900);
    }

    [Fact]
    public void ExcludedAppFiltering_IsCaseInsensitiveTrimmedAndBlocksSnapDragAndResize()
    {
        var adapter = new MockPlatformAdapter();
        var state = WorkspaceState.InitialDefault();
        state = state with
        {
            Settings = state.Settings with
            {
                ExcludedAppIdentifiers = ["  Notepad.EXE  ", "calc.exe"],
            },
        };

        var ctrl = new TesserGridController(state, adapter);
        Assert.True(ctrl.IsAppExcluded("notepad.exe"));
        Assert.True(ctrl.IsAppExcluded("NOTEPAD.EXE"));
        Assert.True(ctrl.IsAppExcluded("  CALC.EXE "));
        Assert.False(ctrl.IsAppExcluded("code.exe"));
        Assert.False(ctrl.IsAppExcluded("   "));
        Assert.False(ctrl.IsAppExcluded(null));

        var excludedWin = new ManagedWindowInfo("ex-1", "notepad.exe", "Notepad", new GridRect(0, 0, 500, 500));
        adapter.FocusedWindow = excludedWin;
        adapter.Frames[excludedWin.Id] = excludedWin.Frame;
        var layout = ctrl.ActiveLayoutForDisplay("DISPLAY1");

        Assert.False(ctrl.SnapWindow(excludedWin, SnapTarget.FromRegular(CellSpan.Single(0, 0)), layout, adapter.Displays[0], "desk-1"));
        Assert.False(ctrl.SnapFrontWindow(SnapTarget.FromRegular(CellSpan.Single(0, 0))));
        Assert.False(ctrl.BeginMoveDrag(excludedWin));
        Assert.False(ctrl.BeginResizeDrag(excludedWin, new ModifierState()));
    }

    [Fact]
    public void OnWindowClosed_ClearsHistorySnappedTrackingMoveDragAndResizeDrag()
    {
        var adapter = new MockPlatformAdapter();
        var win = new ManagedWindowInfo("close-1", "app.exe", "App", new GridRect(20, 20, 400, 300));
        adapter.FocusedWindow = win;
        adapter.Frames[win.Id] = win.Frame;
        var ctrl = new TesserGridController(WorkspaceState.InitialDefault(), adapter);

        Assert.True(ctrl.SnapFrontWindow(SnapTarget.FromRegular(CellSpan.Single(0, 0))));
        Assert.True(ctrl.BeginMoveDrag(win));
        Assert.True(ctrl.IsMoveDragActive);

        ctrl.OnWindowClosed(win.Id);
        Assert.False(ctrl.IsMoveDragActive);
        Assert.False(ctrl.UndoLastSnap()); // Frame history cleared

        // Re-snap, start resize drag, then close window -> clears resize drag
        Assert.True(ctrl.SnapFrontWindow(SnapTarget.FromRegular(CellSpan.Single(0, 0))));
        Assert.True(ctrl.BeginResizeDrag(win, new ModifierState()));
        Assert.True(ctrl.IsResizeDragActive);

        ctrl.OnWindowClosed(win.Id);
        Assert.False(ctrl.IsResizeDragActive);
    }

    [Fact]
    public void DragToSnap_HandlesTriggerReleaseCancelMonitorCrossingAndAlwaysOnTrigger()
    {
        var adapter = new MockPlatformAdapter();
        var win = new ManagedWindowInfo("drag-1", "app.exe", "App", new GridRect(50, 50, 500, 400));
        adapter.Frames[win.Id] = win.Frame;
        var ctrl = new TesserGridController(WorkspaceState.InitialDefault(), adapter);

        // 1. Trigger released mid-drag hides overlay and cancels snap
        Assert.True(ctrl.BeginMoveDrag(win));
        ctrl.UpdateMoveDrag(new GridPoint(200, 200), new ModifierState(Shift: true));
        Assert.Single(adapter.OverlayHistory);
        var hidesBefore = adapter.HideOverlayCount;
        ctrl.UpdateMoveDrag(new GridPoint(220, 200), new ModifierState(Shift: false));
        Assert.Equal(hidesBefore + 1, adapter.HideOverlayCount);
        Assert.False(ctrl.EndMoveDrag(new ModifierState(Shift: false)));

        // 2. Explicit CancelDrag (e.g. right-click) cancels drag and ignores subsequent updates
        Assert.True(ctrl.BeginMoveDrag(win));
        ctrl.UpdateMoveDrag(new GridPoint(200, 200), new ModifierState(Shift: true));
        ctrl.CancelDrag();
        Assert.False(ctrl.IsMoveDragActive);
        Assert.False(ctrl.EndMoveDrag(new ModifierState(Shift: true)));

        // 3. Sweep anchor resets when crossing from DISPLAY1 to DISPLAY2
        Assert.True(ctrl.BeginMoveDrag(win));
        ctrl.UpdateMoveDrag(new GridPoint(200, 200), new ModifierState(Shift: true, Alt: true));
        Assert.Equal("DISPLAY1", adapter.OverlayHistory[^1].Display.Id);
        // Cross onto DISPLAY2 (x >= 1920) while still sweeping -> anchor resets to DISPLAY2 cell (0,0), not spanning from DISPLAY1
        ctrl.UpdateMoveDrag(new GridPoint(2100, 200), new ModifierState(Shift: true, Alt: true));
        var crossedOverlay = adapter.OverlayHistory[^1];
        Assert.Equal("DISPLAY2", crossedOverlay.Display.Id);
        Assert.Equal(SnapTarget.FromRegular(CellSpan.Single(0, 0)), crossedOverlay.HighlightedTarget);
        ctrl.CancelDrag();

        // 4. DragTriggerModifier.None activates overlay and snaps without any modifier key held
        var alwaysOnState = ctrl.State with { Settings = ctrl.State.Settings with { DragTrigger = DragTriggerModifier.None } };
        ctrl.ReplaceState(alwaysOnState, persist: false);
        Assert.True(ctrl.BeginMoveDrag(win));
        ctrl.UpdateMoveDrag(new GridPoint(200, 200), new ModifierState());
        Assert.True(ctrl.EndMoveDrag(new ModifierState()));
        Assert.Equal(FrameCalculator.RectForSpan(CellSpan.Single(0, 0), ctrl.ActiveLayoutForDisplay("DISPLAY1"), adapter.Displays[0].WorkArea), adapter.Frames[win.Id]);
    }

    [Fact]
    public void LinkedResize_UpdatesNeighborsLivePersistsOnEndSuppressesOnModifiersAndRealignsOnLayoutChanges()
    {
        var adapter = new MockPlatformAdapter();
        var display = adapter.Displays[0];
        var ctrl = new TesserGridController(WorkspaceState.InitialDefault(), adapter);
        var layout = ctrl.ActiveLayoutForDisplay(display.Id);

        var winLeft = new ManagedWindowInfo("lr-1", "a.exe", "Left", new GridRect(0, 0, 400, 400));
        var winRight = new ManagedWindowInfo("lr-2", "b.exe", "Right", new GridRect(500, 0, 400, 400));
        Assert.True(ctrl.SnapWindow(winLeft, SnapTarget.FromRegular(CellSpan.Single(0, 0)), layout, display, adapter.ActiveWorkspace.Id));
        Assert.True(ctrl.SnapWindow(winRight, SnapTarget.FromRegular(CellSpan.Single(0, 1)), layout, display, adapter.ActiveWorkspace.Id));

        // Suppression while drag trigger (Shift) or sweep modifier (Alt) is held
        Assert.False(ctrl.BeginResizeDrag(winLeft, new ModifierState(Shift: true)));
        Assert.False(ctrl.BeginResizeDrag(winLeft, new ModifierState(Alt: true)));

        // Start linked resize on Regular grid
        var persistBefore = adapter.PersistCount;
        Assert.True(ctrl.BeginResizeDrag(winLeft, new ModifierState()));
        var leftInit = adapter.Frames[winLeft.Id];
        var rightInit = adapter.Frames[winRight.Id];

        // Suppressed mid-resize when sweep modifier held
        var widerFrame = new GridRect(leftInit.X, leftInit.Y, leftInit.Width + 100, leftInit.Height);
        Assert.False(ctrl.UpdateResizeDrag(widerFrame, new ModifierState(Alt: true)));

        // Live resize updates neighbor frame immediately WITHOUT persisting
        Assert.True(ctrl.UpdateResizeDrag(widerFrame, new ModifierState()));
        Assert.True(adapter.Frames[winRight.Id].X > rightInit.X);
        Assert.Equal(persistBefore, adapter.PersistCount);

        // EndResizeDrag persists exactly once
        Assert.True(ctrl.EndResizeDrag());
        Assert.Equal(persistBefore + 1, adapter.PersistCount);

        // Mosaic linked resize on Focus + Stack
        var focusLayout = ctrl.State.Layouts.First(l => l.Name == "Focus + Stack");
        Assert.True(ctrl.SelectLayout(focusLayout.Id, display.Id, adapter.ActiveWorkspace.Id));
        // SelectLayout realigned snapped windows onto the mosaic layout
        var focusTiles = FrameCalculator.ResolveTiles(focusLayout, display.WorkArea);
        Assert.True(ctrl.SnapWindow(winLeft, focusTiles[0].Target, focusLayout, display, adapter.ActiveWorkspace.Id));
        Assert.True(ctrl.SnapWindow(winRight, focusTiles[1].Target, focusLayout, display, adapter.ActiveWorkspace.Id));

        var persistBeforeMosaic = adapter.PersistCount;
        Assert.True(ctrl.BeginResizeDrag(winLeft, new ModifierState()));
        var focusInit = adapter.Frames[winLeft.Id];
        var stackTopInit = adapter.Frames[winRight.Id];
        var grownFocus = new GridRect(focusInit.X, focusInit.Y, focusInit.Width + 120, focusInit.Height);
        Assert.True(ctrl.UpdateResizeDrag(grownFocus, new ModifierState()));
        Assert.True(adapter.Frames[winRight.Id].X > stackTopInit.X);
        Assert.Equal(persistBeforeMosaic, adapter.PersistCount);
        Assert.True(ctrl.EndResizeDrag());
        Assert.Equal(persistBeforeMosaic + 1, adapter.PersistCount);

        // SaveLayout and ClearWorkspaceOverride realign snapped windows to new geometry
        var updatedGap = ctrl.ActiveLayoutForDisplay(display.Id) with { CellGap = 24 };
        ctrl.SaveLayout(updatedGap, display.Id, adapter.ActiveWorkspace.Id);
        var updatedTiles = FrameCalculator.ResolveTiles(updatedGap, display.WorkArea);
        Assert.Equal(updatedTiles[1].Rect, adapter.Frames[winRight.Id]);

        // Clearing workspace override falls back to display/default layout and realigns windows
        var frameBeforeClear = adapter.Frames[winRight.Id];
        ctrl.ClearWorkspaceOverride(display.Id, adapter.ActiveWorkspace.Id);
        Assert.NotEqual(frameBeforeClear, adapter.Frames[winRight.Id]);
    }
}
