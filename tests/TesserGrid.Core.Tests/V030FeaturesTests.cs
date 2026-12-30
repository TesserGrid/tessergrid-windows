using TesserGrid.Core.Geometry;
using TesserGrid.Core.Localization;
using TesserGrid.Core.Models;
using TesserGrid.Core.Persistence;
using TesserGrid.Core.Runtime;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class V030FeaturesTests
{
    private sealed class V030MockAdapter : IPlatformAdapter
    {
        public List<DisplayInfo> Displays { get; } =
        [
            new("DISPLAY1", "Primary", true, new GridRect(0, 0, 1600, 900), new GridRect(0, 0, 1600, 900)),
        ];

        public List<WorkspaceInfo> Workspaces { get; } =
        [
            new("VD-1", 0, "Desktop 1", true),
            new("VD-2", 1, "Desktop 2", false),
        ];

        public string ActiveWorkspaceId { get; set; } = "VD-1";
        public Dictionary<string, GridRect> Frames { get; } = new(StringComparer.Ordinal);
        public HashSet<string> UnmovableWindowIds { get; } = new(StringComparer.Ordinal);
        public List<ManagedWindowInfo> Windows { get; } = [];
        public ManagedWindowInfo? FocusedWindow { get; set; }
        public Func<string, CancellationToken, Task<bool>>? OnFocusWindowAsync { get; set; }
        public List<string> FocusHistory { get; } = [];
        public List<(string Title, string Subtitle)> Toasts { get; } = [];
        public List<(string WindowId, GridRect Frame)> FrameWrites { get; } = [];

        public IReadOnlyList<DisplayInfo> GetDisplays() => Displays;

        public WorkspaceInfo? GetActiveWorkspace(string? displayId = null) =>
            Workspaces.FirstOrDefault(w => string.Equals(w.Id, ActiveWorkspaceId, StringComparison.Ordinal));

        public IReadOnlyList<WorkspaceInfo> GetWorkspaces(string? displayId = null) =>
            Workspaces.Select(w => w with { IsCurrent = string.Equals(w.Id, ActiveWorkspaceId, StringComparison.Ordinal) }).ToList();

        public ManagedWindowInfo? GetFocusedWindow() =>
            FocusedWindow is null
                ? null
                : FocusedWindow with { Frame = Frames.GetValueOrDefault(FocusedWindow.Id, FocusedWindow.Frame) };

        public IReadOnlyList<ManagedWindowInfo> GetVisibleWindows(string displayId)
        {
            var display = Displays.FirstOrDefault(d => string.Equals(d.Id, displayId, StringComparison.Ordinal));
            if (display is null) return [];
            return Windows
                .Select(w => w with { Frame = Frames.GetValueOrDefault(w.Id, w.Frame) })
                .Where(w =>
                {
                    var center = new GridPoint(w.Frame.MidX, w.Frame.MidY);
                    var inter = display.Frame.Intersect(w.Frame);
                    return display.Frame.Contains(center) || (inter.HasValue && inter.Value.Area >= w.Frame.Area * 0.45);
                })
                .ToList();
        }

        public GridRect? GetWindowFrame(string windowId) =>
            Frames.TryGetValue(windowId, out var rect) ? rect : null;

        public bool SetWindowFrame(string windowId, GridRect frame, GridRect? constrainBounds = null)
        {
            if (UnmovableWindowIds.Contains(windowId)) return false;
            Frames[windowId] = frame;
            FrameWrites.Add((windowId, frame));
            return true;
        }

        public async Task<bool> FocusWindowAsync(string windowId, CancellationToken cancellationToken = default)
        {
            FocusHistory.Add(windowId);
            if (OnFocusWindowAsync is not null)
            {
                return await OnFocusWindowAsync(windowId, cancellationToken);
            }
            var target = Windows.FirstOrDefault(w => string.Equals(w.Id, windowId, StringComparison.Ordinal));
            if (target is null) return false;
            FocusedWindow = target;
            return true;
        }

        public void PersistState(WorkspaceState state) { }
        public void ShowDragOverlay(OverlayState overlay) { }
        public void HideOverlay() { }
        public void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target) { }
        public void FlashToast(DisplayInfo display, string title, string subtitle) => Toasts.Add((title, subtitle));
        public void ToggleGridEditor(DisplayInfo display, string? spaceId) { }
        public bool SwitchToWorkspace(string spaceId)
        {
            if (!Workspaces.Any(w => string.Equals(w.Id, spaceId, StringComparison.Ordinal))) return false;
            ActiveWorkspaceId = spaceId;
            return true;
        }
    }

    [Fact]
    public void NeighborIndex_SkipsEmptySpaceToleratesMinorEdgeOverlapAndPreservesFrontToBackTies()
    {
        var origin = new GridRect(0, 0, 100, 100);
        GridRect[] frames =
        [
            new(-110, 0, 100, 100), // Left
            new(110, 0, 100, 100),  // Right
            new(0, -110, 100, 100), // Up
            new(0, 110, 100, 100),  // Down
        ];
        var doubled = frames.Concat(frames).ToList();
        var directions = new[] { GridDirection.Left, GridDirection.Right, GridDirection.Up, GridDirection.Down };

        for (var i = 0; i < directions.Length; i++)
        {
            Assert.Equal(i, FrameCalculator.NeighborIndex(origin, directions[i], doubled));
            Assert.Null(FrameCalculator.NeighborIndex(origin, directions[i], [origin]));
        }

        // Substantially overlapping background window is deprioritized behind a separate adjacent window
        var overlapping = new GridRect(10, 0, 200, 100);
        Assert.Equal(1, FrameCalculator.NeighborIndex(origin, GridDirection.Right, [overlapping, frames[1]]));

        // Touching edge (cellGap == 0) and minor 2px / 4px rounding overlap still beat a distant window
        var touching = new GridRect(100, 0, 100, 100);
        var minorOverlap2 = new GridRect(98, 0, 100, 100);
        var minorOverlap4 = new GridRect(96, 0, 100, 100);
        var distant = new GridRect(220, 0, 100, 100);
        Assert.Equal(1, FrameCalculator.NeighborIndex(origin, GridDirection.Right, [distant, touching]));
        Assert.Equal(1, FrameCalculator.NeighborIndex(origin, GridDirection.Right, [distant, minorOverlap2]));
        Assert.Equal(1, FrameCalculator.NeighborIndex(origin, GridDirection.Right, [distant, minorOverlap4]));

        // Gaps are bridged cleanly when only a distant window exists
        Assert.Equal(1, FrameCalculator.NeighborIndex(origin, GridDirection.Right, [frames[0], distant]));

        // Non-standardized (inverted) rects still work identically
        var invertedOrigin = new GridRect(100, 100, -100, -100);
        var invertedRight = new GridRect(210, 100, -100, -100);
        Assert.Equal(0, FrameCalculator.NeighborIndex(invertedOrigin, GridDirection.Right, [invertedRight]));
    }

    [Fact]
    public void Dwindle_PreservesSpacingAdaptsToOrientationAndRejectsUnusableLayouts()
    {
        var grid = GridLayout.DefaultTwoByFour();
        var bounds = new GridRect(-1200, 40, 1200, 800);
        var margin = grid.OuterMargin;
        var gap = grid.CellGap;

        var single = grid.Dwindle(1, bounds);
        Assert.NotNull(single);
        Assert.Equal(bounds.InsetBy(margin, margin), FrameCalculator.ResolveTiles(single!, bounds)[0].Rect);

        // Landscape display starts with a vertical (Column) split and alternates
        var layout = grid.Dwindle(5, bounds);
        Assert.NotNull(layout);
        var frames = FrameCalculator.ResolveTiles(layout!, bounds).Select(t => t.Rect).ToList();
        Assert.Equal(5, frames.Count);
        Assert.Equal(frames[1].MinX, frames[0].MaxX + gap);
        Assert.Equal(frames[2].MinY, frames[1].MaxY + gap);
        Assert.Equal(frames[3].MinX, frames[2].MaxX + gap);
        Assert.Equal(frames[4].MinY, frames[3].MaxY + gap);
        // Saved grid is never mutated
        Assert.Null(grid.MosaicRoot);

        // Portrait display starts with a horizontal (Row) split and alternates
        var portraitBounds = new GridRect(0, 0, 1080, 1920);
        var portraitLayout = grid.Dwindle(4, portraitBounds);
        Assert.NotNull(portraitLayout);
        var portraitFrames = FrameCalculator.ResolveTiles(portraitLayout!, portraitBounds).Select(t => t.Rect).ToList();
        Assert.Equal(4, portraitFrames.Count);
        Assert.Equal(portraitFrames[1].MinY, portraitFrames[0].MaxY + gap);
        Assert.Equal(portraitFrames[2].MinX, portraitFrames[1].MaxX + gap);
        Assert.Equal(portraitFrames[3].MinY, portraitFrames[2].MaxY + gap);

        // Exact max window count (SplitNode.MaxDepth + 1 == 13) succeeds on large display, while +1 (14) is rejected
        var largeBounds = new GridRect(0, 0, 16000, 16000);
        var maxLayout = grid.Dwindle(SplitNode.MaxDepth + 1, largeBounds);
        Assert.NotNull(maxLayout);
        Assert.Equal(SplitNode.MaxDepth + 1, FrameCalculator.ResolveTiles(maxLayout!, largeBounds).Count);

        // Unusable counts and tiny/zero bounds return null
        Assert.Null(grid.Dwindle(0, bounds));
        Assert.Null(grid.Dwindle(-2, bounds));
        Assert.Null(grid.Dwindle(1, new GridRect(0, 0, 0, 0)));
        Assert.Null(grid.Dwindle(2, new GridRect(0, 0, 160, 160)));
        Assert.Null(grid.Dwindle(SplitNode.MaxDepth + 2, largeBounds));
    }

    [Fact]
    public void AutomaticTilingSetting_DefaultsFalseRoundTripsAndResets()
    {
        var defaults = AppSettings.CreateDefault();
        Assert.False(defaults.AutomaticTiling);

        // Backward-compatible deserialization of pre-v0.3.0 JSON without automaticTiling defaults to false
        var legacyJson = PresetSerializer.SerializeWorkspaceStateJson(WorkspaceState.InitialDefault())
            .Replace("\"automaticTiling\": false,\n", "", StringComparison.Ordinal)
            .Replace("\"automaticTiling\": false,\r\n", "", StringComparison.Ordinal);
        var legacyLoaded = PresetSerializer.ParseWorkspaceStateJson(legacyJson);
        Assert.False(legacyLoaded.Settings.AutomaticTiling);

        // Round-trip true value
        var enabled = legacyLoaded with
        {
            Settings = legacyLoaded.Settings with { AutomaticTiling = true },
        };
        var reloaded = PresetSerializer.ParseWorkspaceStateJson(PresetSerializer.SerializeWorkspaceStateJson(enabled));
        Assert.True(reloaded.Settings.AutomaticTiling);

        // Settings reset restores default false
        var reset = reloaded.ResetSettingsToDefaults();
        Assert.False(reset.Settings.AutomaticTiling);
    }

    [Fact]
    public void AutomaticMembership_TracksWindowSetWithinSingleSpace()
    {
        var one = new AutomaticMembership("VD-1", new HashSet<string>(["100"], StringComparer.Ordinal));
        var both = new AutomaticMembership("VD-1", new HashSet<string>(["100", "200"], StringComparer.Ordinal));
        var reordered = new AutomaticMembership("VD-1", new HashSet<string>(["200", "100"], StringComparer.Ordinal));
        var otherSpace = new AutomaticMembership("VD-2", new HashSet<string>(["200"], StringComparer.Ordinal));
        var empty = new AutomaticMembership("VD-1", new HashSet<string>(StringComparer.Ordinal));

        Assert.False(empty.ShouldTile(null));
        Assert.True(one.ShouldTile(empty));
        Assert.False(one.ShouldTile(null));
        Assert.True(both.ShouldTile(one));
        Assert.True(one.ShouldTile(both));
        Assert.False(reordered.ShouldTile(both));
        Assert.False(otherSpace.ShouldTile(both));
    }

    [Fact]
    public void AvailableTiles_ReservesOnlySignificantlyOverlappingTilesWith4PxTolerance()
    {
        var bounds = new GridRect(0, 0, 1600, 900);
        var tiles = FrameCalculator.ResolveTiles(GridLayout.DefaultTwoByFour(), bounds);

        Assert.Equal(tiles.Skip(1).ToList(), TesserGridController.AvailableTiles(tiles, [tiles[0].Rect]));
        Assert.Empty(TesserGridController.AvailableTiles(tiles, [bounds]));
        Assert.Equal(tiles, TesserGridController.AvailableTiles(tiles, []));

        // Flush touching edges (cellGap == 0) and <= 4px spillover must not reserve adjacent tile
        var flushLayout = GridLayout.Uniform("Flush", 1, 2, outerMargin: 0, cellGap: 0);
        var flushTiles = FrameCalculator.ResolveTiles(flushLayout, bounds);
        var slightSpillover2 = new GridRect(
            flushTiles[0].Rect.MinX,
            flushTiles[0].Rect.MinY,
            flushTiles[0].Rect.Width + 2,
            flushTiles[0].Rect.Height);
        var slightSpillover4 = new GridRect(
            flushTiles[0].Rect.MinX,
            flushTiles[0].Rect.MinY,
            flushTiles[0].Rect.Width + 4,
            flushTiles[0].Rect.Height);
        var realSpillover6 = new GridRect(
            flushTiles[0].Rect.MinX,
            flushTiles[0].Rect.MinY,
            flushTiles[0].Rect.Width + 6,
            flushTiles[0].Rect.Height);

        var expectedSecond = new List<ResolvedTile> { flushTiles[1] };
        Assert.Equal(expectedSecond, TesserGridController.AvailableTiles(flushTiles, [flushTiles[0].Rect]));
        Assert.Equal(expectedSecond, TesserGridController.AvailableTiles(flushTiles, [slightSpillover2]));
        Assert.Equal(expectedSecond, TesserGridController.AvailableTiles(flushTiles, [slightSpillover4]));
        Assert.Empty(TesserGridController.AvailableTiles(flushTiles, [realSpillover6]));
    }

    [Fact]
    public void Controller_DwindleTilesPreservesUndoDoesNotPolluteSnappedStateAndReportsPartialAndLimitToasts()
    {
        var adapter = new V030MockAdapter();
        var w1 = new ManagedWindowInfo("1", "code.exe", "Editor", new GridRect(20, 20, 500, 400));
        var w2 = new ManagedWindowInfo("2", "wt.exe", "Terminal", new GridRect(100, 100, 500, 400));
        var excluded = new ManagedWindowInfo("3", "Calc.EXE", "Calculator", new GridRect(200, 200, 300, 300));
        adapter.Windows.AddRange([w1, w2, excluded]);
        adapter.Frames["1"] = w1.Frame;
        adapter.Frames["2"] = w2.Frame;
        adapter.Frames["3"] = excluded.Frame;
        adapter.FocusedWindow = w2;

        var initial = WorkspaceState.InitialDefault();
        initial = initial with
        {
            Settings = initial.Settings with { ExcludedAppIdentifiers = ["  calc.exe  "] },
        };
        var ctrl = new TesserGridController(initial, adapter);

        // Snap w1 to regular grid first so we can verify Dwindle clears stale snapped state
        Assert.True(ctrl.SnapWindow(w1, SnapTarget.FromRegular(CellSpan.Single(0, 0)), initial.Layouts[0], adapter.Displays[0], "VD-1"));
        var w1PreDwindle = adapter.Frames["1"];

        var tiled = ctrl.TileAllOpenWindows(showFeedback: true, dwindle: true);
        Assert.Equal(2, tiled);
        // Focused window (w2) went into Tile 1 (left half), w1 went into Tile 2 (right half), excluded untouched
        Assert.True(adapter.Frames["2"].MinX < adapter.Frames["1"].MinX);
        Assert.Equal(excluded.Frame, adapter.Frames["3"]);
        Assert.Equal(("Tiled 2 Windows", "Dwindle"), adapter.Toasts[^1]);

        // Undo restores w2 back to its pre-Dwindle frame
        Assert.True(ctrl.UndoLastSnap(showFeedback: false));
        Assert.Equal(w2.Frame, adapter.Frames["2"]);

        // RealignAllDisplays should NOT snap w1 back to old regular-grid tile because Dwindle cleared tracked state
        var writesBeforeRealign = adapter.FrameWrites.Count;
        ctrl.RealignAllDisplays();
        Assert.Equal(writesBeforeRealign, adapter.FrameWrites.Count);
        Assert.NotEqual(w1PreDwindle, adapter.Frames["1"]);

        // Partial failure reports "Tiled 1 of 2 Windows"
        adapter.UnmovableWindowIds.Add("1");
        var partial = ctrl.TileAllOpenWindows(showFeedback: true, dwindle: true);
        Assert.Equal(1, partial);
        Assert.Equal(("Tiled 1 of 2 Windows", "Dwindle"), adapter.Toasts[^1]);
        adapter.UnmovableWindowIds.Clear();

        // Exceeding Dwindle max depth (14 windows) emits limit toast and moves nothing
        for (var i = 10; i < 24; i++)
        {
            var w = new ManagedWindowInfo(i.ToString(), "app.exe", $"Win {i}", new GridRect(50, 50, 400, 300));
            adapter.Windows.Add(w);
            adapter.Frames[w.Id] = w.Frame;
        }
        var writesBeforeLimit = adapter.FrameWrites.Count;
        Assert.Equal(0, ctrl.TileAllOpenWindows(showFeedback: true, dwindle: true));
        Assert.Equal(writesBeforeLimit, adapter.FrameWrites.Count);
        Assert.Equal(("Too Many Windows for Dwindle", ""), adapter.Toasts[^1]);
    }

    [Fact]
    public void Controller_AutomaticTilingPreservesBaselineReflowsOnMembershipChangeReservesRuleTilesAndSkipsExcluded()
    {
        var adapter = new V030MockAdapter();
        var wRule = new ManagedWindowInfo("r1", "slack.exe", "Slack", new GridRect(8, 8, 388, 438));
        var w1 = new ManagedWindowInfo("w1", "code.exe", "Editor", new GridRect(500, 100, 600, 500));
        var wExcl = new ManagedWindowInfo("ex1", "OBS64.EXE", "OBS", new GridRect(700, 200, 500, 400));
        adapter.Windows.AddRange([wRule, w1, wExcl]);
        adapter.Frames["r1"] = wRule.Frame;
        adapter.Frames["w1"] = w1.Frame;
        adapter.Frames["ex1"] = wExcl.Frame;
        adapter.FocusedWindow = w1;

        var state = WorkspaceState.InitialDefault();
        state = state with
        {
            Settings = state.Settings with
            {
                AutomaticTiling = true,
                ExcludedAppIdentifiers = ["obs64.exe"],
            },
        };
        var ctrl = new TesserGridController(state, adapter);
        ctrl.CreateWindowRule("slack.exe", tileIndex: 1);

        // Initial baseline capture moves nothing
        ctrl.ResetAutomaticTilingMembership();
        Assert.Empty(adapter.FrameWrites);

        // New window opens -> membership changes -> reflows w1 & w2 into tiles 2 and 3 (reserving tile 1 for slack.exe)
        var w2 = new ManagedWindowInfo("w2", "wt.exe", "Terminal", new GridRect(900, 300, 500, 400));
        adapter.Windows.Add(w2);
        adapter.Frames["w2"] = w2.Frame;

        var reflowed = ctrl.UpdateAutomaticTilingMembership();
        Assert.Equal(2, reflowed);
        var layout = ctrl.State.ResolveLayoutForWorkspace("DISPLAY1", "VD-1");
        var tiles = FrameCalculator.ResolveTiles(layout, adapter.Displays[0].WorkArea);
        // Tile 0 was reserved by slack.exe rule; w1 (focused) gets Tile 1, w2 gets Tile 2; excluded untouched
        Assert.Equal(tiles[1].Rect, adapter.Frames["w1"]);
        Assert.Equal(tiles[2].Rect, adapter.Frames["w2"]);
        Assert.Equal(wExcl.Frame, adapter.Frames["ex1"]);

        // Subsequent check with identical membership does not re-tile
        var writesAfterReflow = adapter.FrameWrites.Count;
        Assert.Equal(0, ctrl.UpdateAutomaticTilingMembership());
        Assert.Equal(writesAfterReflow, adapter.FrameWrites.Count);

        // Virtual Desktop switch preserves arrangement on destination desktop until next change
        adapter.ActiveWorkspaceId = "VD-2";
        var w3 = new ManagedWindowInfo("w3", "firefox.exe", "Browser", new GridRect(100, 100, 700, 500));
        adapter.Windows.Add(w3);
        adapter.Frames["w3"] = w3.Frame;
        Assert.Equal(0, ctrl.UpdateAutomaticTilingMembership());
        Assert.Equal(writesAfterReflow, adapter.FrameWrites.Count);

        // Closing Grid Editor captures baseline without reflowing
        ctrl.SetGridEditorOpen(true);
        var w4 = new ManagedWindowInfo("w4", "notepad.exe", "Notes", new GridRect(120, 120, 400, 300));
        adapter.Windows.Add(w4);
        adapter.Frames["w4"] = w4.Frame;
        Assert.Equal(0, ctrl.UpdateAutomaticTilingMembership());
        ctrl.SetGridEditorOpen(false);
        Assert.Equal(writesAfterReflow, adapter.FrameWrites.Count);
    }

    [Fact]
    public async Task Controller_FocusQueueSerializesCommandsAndPauseCancelsInFlightAndQueuedTasks()
    {
        var adapter = new V030MockAdapter();
        var ctrl = new TesserGridController(WorkspaceState.InitialDefault(), adapter);

        var position = 0;
        var first = ctrl.EnqueueFocus(async ct =>
        {
            await Task.Yield();
            position = 1;
        });
        var second = ctrl.EnqueueFocus(_ =>
        {
            position += 1;
            return Task.CompletedTask;
        });
        await Task.WhenAll(first, second);
        Assert.Equal(2, position);

        // Pause must cancel an in-flight focus task AND discard queued followers even if resumed immediately
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inFlightSawCancellation = false;
        var inFlight = ctrl.EnqueueFocus(async ct =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
            catch (OperationCanceledException)
            {
                inFlightSawCancellation = ct.IsCancellationRequested;
            }
            if (!ct.IsCancellationRequested)
            {
                position += 10;
            }
        });
        var queued = ctrl.EnqueueFocus(_ =>
        {
            position += 1;
            return Task.CompletedTask;
        });

        await started.Task;
        ctrl.TogglePause(); // pause
        ctrl.TogglePause(); // resume immediately
        await Task.WhenAll(inFlight, queued);

        Assert.True(inFlightSawCancellation);
        Assert.Equal(2, position);

        // Subsequent focus commands after resuming still execute normally
        await ctrl.EnqueueFocus(_ =>
        {
            position += 1;
            return Task.CompletedTask;
        });
        Assert.Equal(3, position);
    }

    [Fact]
    public async Task Controller_FocusNeighborHandlesSuccessNoNeighborExclusionsAndFailureToast()
    {
        var adapter = new V030MockAdapter();
        var left = new ManagedWindowInfo("left", "code.exe", "Code", new GridRect(0, 0, 500, 800));
        var excludedMiddle = new ManagedWindowInfo("excl", "Spotify.EXE", "Spotify", new GridRect(520, 0, 400, 800));
        var right = new ManagedWindowInfo("right", "wt.exe", "Terminal", new GridRect(960, 0, 500, 800));
        adapter.Windows.AddRange([left, excludedMiddle, right]);
        adapter.Frames["left"] = left.Frame;
        adapter.Frames["excl"] = excludedMiddle.Frame;
        adapter.Frames["right"] = right.Frame;
        adapter.FocusedWindow = left;

        var state = WorkspaceState.InitialDefault();
        state = state with
        {
            Settings = state.Settings with { ExcludedAppIdentifiers = ["spotify.exe"] },
        };
        var ctrl = new TesserGridController(state, adapter);

        // Focus right skips excluded middle window and activates right window
        Assert.Equal(FocusNeighborResult.Focused, await ctrl.FocusNeighborAsync(GridDirection.Right));
        Assert.Equal("right", adapter.FocusedWindow?.Id);
        Assert.Empty(adapter.Toasts);

        // Focus right again at edge is a quiet no-op (no toast)
        Assert.Equal(FocusNeighborResult.NoNeighbor, await ctrl.FocusNeighborAsync(GridDirection.Right));
        Assert.Empty(adapter.Toasts);

        // Activation failure emits error toast
        adapter.OnFocusWindowAsync = (_, _) => Task.FromResult(false);
        Assert.Equal(FocusNeighborResult.Failed, await ctrl.FocusNeighborAsync(GridDirection.Left));
        Assert.Single(adapter.Toasts);
        Assert.Equal(("Unable to Focus Window", ""), adapter.Toasts[0]);
    }

    [Fact]
    public void Localization_CoversV030PtBrStrings()
    {
        try
        {
            TesserGridStrings.SetCultureOverride("pt-BR");
            Assert.Equal("Focar Janela", TesserGridStrings.T("Focus Window"));
            Assert.Equal("Focar Janela à Esquerda", TesserGridStrings.T("Focus Window Left"));
            Assert.Equal("Organizar Janelas com Dwindle", TesserGridStrings.T("Tile Windows with Dwindle"));
            Assert.Equal("2 de 3 Janelas Organizadas", TesserGridStrings.Format("Tiled {0} of {1} Windows", 2, 3));
            Assert.Equal("Janelas Demais para o Dwindle", TesserGridStrings.T("Too Many Windows for Dwindle"));
            Assert.Equal("Não foi possível focar a janela", TesserGridStrings.T("Unable to Focus Window"));
            Assert.Equal("Organizar Janelas Automaticamente", TesserGridStrings.T("Automatically Tile Windows"));
        }
        finally
        {
            TesserGridStrings.SetCultureOverride(null);
        }
    }
}
