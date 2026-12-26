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
        public Dictionary<string, GridRect> Frames { get; } = new(StringComparer.Ordinal);
        public ManagedWindowInfo? FocusedWindow { get; set; }
        public List<OverlayState> OverlayHistory { get; } = [];
        public List<(string Title, string Subtitle)> Toasts { get; } = [];
        public int PersistCount { get; private set; }
        public bool EditorToggleCalled { get; private set; }

        public IReadOnlyList<DisplayInfo> GetDisplays() => Displays;
        public WorkspaceInfo? GetActiveWorkspace(string? displayId = null) => ActiveWorkspace;
        public IReadOnlyList<WorkspaceInfo> GetWorkspaces(string? displayId = null) => [ActiveWorkspace];
        public ManagedWindowInfo? GetFocusedWindow() => FocusedWindow;
        public GridRect? GetWindowFrame(string windowId) => Frames.TryGetValue(windowId, out var r) ? r : null;

        public bool SetWindowFrame(string windowId, GridRect frame, GridRect? constrainBounds = null)
        {
            Frames[windowId] = frame;
            return true;
        }

        public void PersistState(WorkspaceState state) => PersistCount++;
        public void ShowDragOverlay(OverlayState overlay) => OverlayHistory.Add(overlay);
        public void HideOverlay() { }
        public void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target) { }
        public void FlashToast(DisplayInfo display, string title, string subtitle) => Toasts.Add((title, subtitle));
        public void ToggleGridEditor(DisplayInfo display, string? spaceId) => EditorToggleCalled = true;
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
}
