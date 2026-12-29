using TesserGrid.Core.Geometry;
using TesserGrid.Core.Localization;
using TesserGrid.Core.Models;
using TesserGrid.Core.Persistence;
using TesserGrid.Core.Runtime;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class V022FeaturesTests
{
    private sealed class V022MockAdapter : IPlatformAdapter
    {
        public List<DisplayInfo> Displays { get; } =
        [
            new("DISPLAY1", "Primary", true, new GridRect(0, 0, 1600, 1000), new GridRect(0, 0, 1600, 1000)),
        ];

        public List<WorkspaceInfo> Workspaces { get; } =
        [
            new("VD-1", 0, "Desktop 1", true),
            new("VD-2", 1, "Desktop 2", false),
        ];

        public string ActiveWorkspaceId { get; set; } = "VD-1";
        public Dictionary<string, GridRect> Frames { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> WindowSpaces { get; } = new(StringComparer.Ordinal);
        public List<ManagedWindowInfo> Windows { get; } = [];
        public ManagedWindowInfo? FocusedWindow { get; set; }
        public bool QuickSnapOpen { get; private set; }
        public List<(string Title, string Subtitle)> Toasts { get; } = [];

        public IReadOnlyList<DisplayInfo> GetDisplays() => Displays;
        public WorkspaceInfo? GetActiveWorkspace(string? displayId = null) =>
            Workspaces.FirstOrDefault(w => w.Id == ActiveWorkspaceId);
        public IReadOnlyList<WorkspaceInfo> GetWorkspaces(string? displayId = null) =>
            Workspaces.Select(w => w with { IsCurrent = w.Id == ActiveWorkspaceId }).ToList();
        public ManagedWindowInfo? GetFocusedWindow() =>
            FocusedWindow is null ? null : FocusedWindow with { Frame = Frames.GetValueOrDefault(FocusedWindow.Id, FocusedWindow.Frame) };
        public IReadOnlyList<ManagedWindowInfo> GetVisibleWindows(string displayId) =>
            Windows.Where(w => WindowSpaces.GetValueOrDefault(w.Id, ActiveWorkspaceId) == ActiveWorkspaceId)
                .Select(w => w with { Frame = Frames.GetValueOrDefault(w.Id, w.Frame) })
                .ToList();
        public GridRect? GetWindowFrame(string windowId) => Frames.TryGetValue(windowId, out var r) ? r : null;
        public bool SetWindowFrame(string windowId, GridRect frame, GridRect? constrainBounds = null)
        {
            Frames[windowId] = frame;
            return true;
        }
        public void PersistState(WorkspaceState state) { }
        public void ShowDragOverlay(OverlayState overlay) { }
        public void HideOverlay() { }
        public void ShowQuickSnapOverlay(QuickSnapOverlayState overlay) => QuickSnapOpen = true;
        public void HideQuickSnapOverlay() => QuickSnapOpen = false;
        public void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target) { }
        public void FlashToast(DisplayInfo display, string title, string subtitle) => Toasts.Add((title, subtitle));
        public void ToggleGridEditor(DisplayInfo display, string? spaceId) { }
        public bool SwitchToWorkspace(string spaceId)
        {
            if (!Workspaces.Any(w => w.Id == spaceId)) return false;
            ActiveWorkspaceId = spaceId;
            return true;
        }
        public bool MoveWindowToWorkspace(string windowId, string spaceId, bool follow)
        {
            if (!Workspaces.Any(w => w.Id == spaceId)) return false;
            WindowSpaces[windowId] = spaceId;
            if (follow) ActiveWorkspaceId = spaceId;
            return true;
        }
    }

    [Fact]
    public void FrameCalculator_QuickSnapKeysHalvesQuartersAndCentering()
    {
        var screen = new GridRect(0, 0, 1600, 1000);
        var regular = GridLayout.Uniform("2x4", 2, 4, outerMargin: 10, cellGap: 10);
        var mosaic = GridLayout.Mosaic("Focus + Stack", SplitNode.FocusAndStack(), outerMargin: 10, cellGap: 10);

        Assert.Null(FrameCalculator.QuickSnapKeyLabel(0));
        Assert.Equal("1", FrameCalculator.QuickSnapKeyLabel(1));
        Assert.Equal("0", FrameCalculator.QuickSnapKeyLabel(10));
        Assert.Equal("A", FrameCalculator.QuickSnapKeyLabel(11));
        Assert.Equal("Z", FrameCalculator.QuickSnapKeyLabel(36));
        Assert.Null(FrameCalculator.QuickSnapKeyLabel(37));

        Assert.Equal(1, FrameCalculator.OneBasedTileIndexForQuickSnapKey("1"));
        Assert.Equal(10, FrameCalculator.OneBasedTileIndexForQuickSnapKey("0"));
        Assert.Equal(11, FrameCalculator.OneBasedTileIndexForQuickSnapKey("a"));
        Assert.Equal(36, FrameCalculator.OneBasedTileIndexForQuickSnapKey("Z"));
        Assert.Null(FrameCalculator.OneBasedTileIndexForQuickSnapKey("?"));

        Assert.Equal(SnapTarget.FromRegular(new CellSpan(0, 1, 0, 1)), FrameCalculator.HalfTarget(GridDirection.Left, regular, screen));
        Assert.Equal(SnapTarget.FromRegular(new CellSpan(0, 1, 2, 3)), FrameCalculator.HalfTarget(GridDirection.Right, regular, screen));
        Assert.Equal(SnapTarget.FromRegular(new CellSpan(1, 1, 2, 3)), FrameCalculator.QuarterTarget(GridDirection.Right, GridDirection.Down, regular, screen));

        var mosaicLeft = FrameCalculator.HalfTarget(GridDirection.Left, mosaic, screen);
        var mosaicRight = FrameCalculator.HalfTarget(GridDirection.Right, mosaic, screen);
        Assert.IsType<SnapTarget.Mosaic>(mosaicLeft);
        Assert.IsType<SnapTarget.Mosaic>(mosaicRight);
        Assert.Single(((SnapTarget.Mosaic)mosaicLeft).LeafIds);
        Assert.Equal(2, ((SnapTarget.Mosaic)mosaicRight).LeafIds.Count);

        Assert.Equal(new GridRect(400, 200, 800, 600), FrameCalculator.CenteredRect(800, 600, screen, 10));
        Assert.Equal(new GridRect(10, 10, 1580, 980), FrameCalculator.CenteredRect(2400, 1400, screen, 10));
    }

    [Fact]
    public void SchemaV4_PersistsWindowRulesMoveShortcutsAndSeedsMissingDefaults()
    {
        var baseLayout = GridLayout.DefaultTwoByFour();
        var focus = GridLayout.Mosaic("Focus + Stack", SplitNode.FocusAndStack());
        var state = WorkspaceState.Create([baseLayout, focus], defaultLayoutId: baseLayout.Id);

        var moveShortcut = new ShortcutBinding("2", new ShortcutModifiers(Alt: true, Shift: true));
        state = state.SetSpaceMoveShortcut("VD-2", moveShortcut);
        state = state.SetSpaceMoveShortcut("VD-STALE", moveShortcut);
        Assert.Equal(moveShortcut, state.MoveShortcutForSpace("VD-2"));
        Assert.Equal(1, state.UnusedWorkspaceAssignmentCount(new HashSet<string>(["VD-2"])));

        var (pruned, removed) = state.PruneWorkspaceAssignments(new HashSet<string>(["VD-2"]));
        Assert.Equal(1, removed);
        state = pruned;
        Assert.Null(state.MoveShortcutForSpace("VD-STALE"));

        var general = WindowRule.Create("  wt.exe  ", tileIndex: 0, layoutId: focus.Id);
        var specific = WindowRule.Create("wt.exe", windowTitleContains: "Logs", tileIndex: 99, layoutId: focus.Id);
        Assert.Equal("wt.exe", general.AppIdentifier);
        Assert.Equal(1, general.TileIndex);
        Assert.Equal(WindowRule.MaxTileIndex, specific.TileIndex);

        state = state.UpsertWindowRule(general).UpsertWindowRule(specific);
        Assert.Equal(specific.Id, state.MatchingWindowRule("WT.EXE", "Server logs")?.Id);
        Assert.Equal(general.Id, state.MatchingWindowRule("wt.exe", "PowerShell")?.Id);

        var reloaded = PresetSerializer.ParseWorkspaceStateJson(PresetSerializer.SerializeWorkspaceStateJson(state));
        Assert.Equal(WorkspaceState.CurrentSchemaVersion, reloaded.SchemaVersion);
        Assert.Equal(2, reloaded.WindowRules.Count);
        Assert.Equal(moveShortcut, reloaded.MoveShortcutForSpace("VD-2"));

        // MergeImportedLayouts deduplicates defaults across installations
        var machineB = WorkspaceState.InitialDefault();
        var initialCount = machineB.Layouts.Count;
        var custom = GridLayout.Uniform("Studio 3 × 3", 3, 3, isDefault: false);
        var (merged, count) = machineB.MergeImportedLayouts([.. GridLayout.StarterPresets(), custom]);
        Assert.Equal(initialCount + 1, count);
        Assert.Equal(initialCount + 1, merged.Layouts.Count);
        Assert.Equal("Studio 3 × 3 2", merged.UniqueLayoutName("Studio 3 × 3"));
    }

    [Fact]
    public void Controller_SupportsTileAllSwapCenterQuickSnapMoveDesktopRulesEdgeSnapUnsnapAndPause()
    {
        var adapter = new V022MockAdapter();
        var w1 = new ManagedWindowInfo("w1", "wt.exe", "Terminal", new GridRect(8, 8, 388, 488));
        var w2 = new ManagedWindowInfo("w2", "firefox.exe", "Browser", new GridRect(404, 8, 388, 488));
        adapter.Windows.AddRange([w1, w2]);
        adapter.Frames["w1"] = w1.Frame;
        adapter.Frames["w2"] = w2.Frame;
        adapter.WindowSpaces["w1"] = "VD-1";
        adapter.WindowSpaces["w2"] = "VD-1";
        adapter.FocusedWindow = w1;

        var initial = WorkspaceState.InitialDefault();
        var ctrl = new TesserGridController(
            initial with
            {
                Settings = initial.Settings with { EnableEdgeSnapping = true, RestoreSizeOnUnsnap = true },
            },
            adapter);

        Assert.Equal(2, ctrl.TileAllOpenWindows(true));
        var tile1 = adapter.Frames["w1"];
        var tile2 = adapter.Frames["w2"];
        Assert.True(tile1.X < tile2.X);

        Assert.True(ctrl.SwapFrontWindow(GridDirection.Right, true));
        Assert.Equal(tile2, adapter.Frames["w1"]);
        Assert.Equal(tile1, adapter.Frames["w2"]);

        Assert.True(ctrl.CenterFrontWindow(true));
        Assert.True(ctrl.ToggleQuickSnapOverlay());
        Assert.True(adapter.QuickSnapOpen);
        Assert.True(ctrl.CommitQuickSnapTarget(SnapTarget.FromRegular(CellSpan.Single(0, 0))));
        Assert.False(adapter.QuickSnapOpen);

        Assert.True(ctrl.MoveFrontWindowToAdjacentDesktop(1, true));
        Assert.Equal("VD-2", adapter.WindowSpaces["w1"]);
        Assert.Equal("VD-2", adapter.ActiveWorkspaceId);

        // Rule snaps newly created window once
        ctrl.CreateWindowRule("code.exe", tileIndex: 2);
        var w3 = new ManagedWindowInfo("w3", "code.exe", "Editor", new GridRect(50, 50, 700, 500));
        adapter.Frames["w3"] = w3.Frame;
        Assert.True(ctrl.ApplyMatchingRuleToWindow(w3));
        Assert.False(ctrl.ApplyMatchingRuleToWindow(w3));

        // Edge snap left half + restore original 700x500 on unsnap
        var noMods = new ModifierState();
        Assert.True(ctrl.BeginMoveDrag(w3, 1000));
        ctrl.UpdateMoveDrag(new GridPoint(2, 300), noMods, 1050);
        Assert.True(ctrl.EndMoveDrag(noMods, new GridPoint(2, 300)));
        Assert.True(adapter.Frames["w3"].Width > 750);

        Assert.True(ctrl.BeginMoveDrag(w3, 2000));
        ctrl.UpdateMoveDrag(new GridPoint(500, 500), noMods, 2050);
        Assert.False(ctrl.EndMoveDrag(noMods, new GridPoint(500, 500)));
        Assert.Equal(700, adapter.Frames["w3"].Width);
        Assert.Equal(500, adapter.Frames["w3"].Height);

        // Pause gates shortcuts except TogglePause
        Assert.True(ctrl.TogglePause(true));
        Assert.False(ctrl.SnapFrontWindowHalf(GridDirection.Left, true));
        ctrl.HandleShortcutAction(ShortcutAction.TogglePause);
        Assert.False(ctrl.IsPaused);
    }

    [Fact]
    public void UpdateEvaluator_RejectsDotSegmentTraversalAndLocalizesPtBr()
    {
        Assert.True(UpdateReleaseEvaluator.IsAllowedDownloadUrl(
            "https://github.com/TesserGrid/tessergrid-windows/releases/download/v0.2.2/app.zip"));
        Assert.False(UpdateReleaseEvaluator.IsAllowedDownloadUrl(
            "https://github.com/TesserGrid/tessergrid-windows/releases/download/../evil/app.zip"));
        Assert.False(UpdateReleaseEvaluator.IsAllowedReleasePageUrl(
            "https://evil.example/TesserGrid/tessergrid-windows/releases"));

        var now = DateTimeOffset.UtcNow;
        Assert.True(UpdateReleaseEvaluator.IsAutomaticCheckDue(null, now));
        Assert.False(UpdateReleaseEvaluator.IsAutomaticCheckDue(now.AddHours(-2), now));
        Assert.True(UpdateReleaseEvaluator.IsAutomaticCheckDue(now.AddHours(-25), now));

        try
        {
            TesserGridStrings.SetCultureOverride("pt-BR");
            Assert.Equal("Sobreposição de Encaixe Rápido", TesserGridStrings.T("Quick Snap Overlay"));
            TesserGridStrings.SetCultureOverride("en-US");
            Assert.Equal("Quick Snap Overlay", TesserGridStrings.T("Quick Snap Overlay"));
        }
        finally
        {
            TesserGridStrings.SetCultureOverride(null);
        }
    }
}
