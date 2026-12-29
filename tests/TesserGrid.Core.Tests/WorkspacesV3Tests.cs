using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using TesserGrid.Core.Persistence;
using TesserGrid.Core.Runtime;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class WorkspacesV3Tests
{
    private sealed class WorkspaceMockAdapter : IPlatformAdapter
    {
        public List<DisplayInfo> Displays { get; set; } =
        [
            new("DISPLAY-RIGHT", "Right Monitor", false, new GridRect(1920, 0, 1920, 1080), new GridRect(1920, 0, 1920, 1040)),
            new("DISPLAY-LEFT", "Left Monitor", true, new GridRect(0, 0, 1920, 1080), new GridRect(0, 0, 1920, 1040)),
        ];

        public Dictionary<string, WorkspaceInfo> ActiveByDisplay { get; } = new(StringComparer.Ordinal)
        {
            ["DISPLAY-LEFT"] = new("desk-1", 1, "Desktop 1", true),
            ["DISPLAY-RIGHT"] = new("desk-2", 2, "Desktop 2", true),
        };

        public List<WorkspaceInfo> AllWorkspaces { get; set; } =
        [
            new("desk-1", 1, "Desktop 1", true),
            new("desk-2", 2, "Desktop 2", false),
        ];

        public List<string> SwitchedSpaceIds { get; } = [];
        public List<(List<string> Assigned, bool HideOthers, List<string> Excluded)> VisibilityCalls { get; } = [];
        public List<(string Title, string Subtitle)> Toasts { get; } = [];

        public IReadOnlyList<DisplayInfo> GetDisplays() => Displays;
        public WorkspaceInfo? GetActiveWorkspace(string? displayId = null) =>
            displayId is not null && ActiveByDisplay.TryGetValue(displayId, out var ws)
                ? ws
                : ActiveByDisplay["DISPLAY-LEFT"];
        public IReadOnlyList<WorkspaceInfo> GetWorkspaces(string? displayId = null) => AllWorkspaces;
        public ManagedWindowInfo? GetFocusedWindow() => null;
        public GridRect? GetWindowFrame(string windowId) => null;
        public bool SetWindowFrame(string windowId, GridRect frame, GridRect? constrainBounds = null) => true;
        public void PersistState(WorkspaceState state) { }
        public void ShowDragOverlay(OverlayState overlay) { }
        public void HideOverlay() { }
        public void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target) { }
        public void FlashToast(DisplayInfo display, string title, string subtitle) => Toasts.Add((title, subtitle));
        public void ToggleGridEditor(DisplayInfo display, string? spaceId) { }

        public bool SwitchToWorkspace(string spaceId)
        {
            SwitchedSpaceIds.Add(spaceId);
            var target = AllWorkspaces.FirstOrDefault(w => string.Equals(w.Id, spaceId, StringComparison.Ordinal));
            if (target is null) return false;
            ActiveByDisplay["DISPLAY-LEFT"] = target with { IsCurrent = true };
            return true;
        }

        public void ApplyWorkspaceAppVisibility(
            IReadOnlySet<string> assignedAppIds,
            bool hideOtherApps,
            IReadOnlySet<string> excludedAppIds)
        {
            VisibilityCalls.Add((
                assignedAppIds.OrderBy(s => s, StringComparer.Ordinal).ToList(),
                hideOtherApps,
                excludedAppIds.OrderBy(s => s, StringComparer.Ordinal).ToList()));
        }
    }

    [Fact]
    public void SchemaV3_PersistsCustomSpaceNamesShortcutsLogicalWorkspacesAndHandlesDeletionAndPruning()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"tessergrid-v3-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var store = new FilePresetStore(Path.Combine(dir, "state.json"));
            var baseLayout = GridLayout.DefaultTwoByFour();
            var focusLayout = GridLayout.Mosaic("Focus + Stack", SplitNode.FocusAndStack(), isDefault: false);
            var altW = new ShortcutBinding("w", new ShortcutModifiers(Alt: true));
            var alt1 = new ShortcutBinding("1", new ShortcutModifiers(Alt: true));

            var state = WorkspaceState.Create(layouts: [baseLayout, focusLayout], defaultLayoutId: baseLayout.Id)
                .SetCustomSpaceName("SPACE-1", "  Work Desk  ")
                .SetCustomSpaceName("SPACE-EMPTY", "   ")
                .SetSpaceShortcut("SPACE-1", alt1)
                .SetSpaceShortcut("SPACE-STALE", alt1);

            Assert.Equal("Work Desk", state.CustomNameForSpace("SPACE-1"));
            Assert.Null(state.CustomNameForSpace("SPACE-EMPTY"));
            Assert.Equal(alt1, state.ShortcutForSpace("SPACE-1"));

            var work = LogicalWorkspace.Create(
                name: "Work",
                symbolName: "briefcase.fill",
                layoutId: focusLayout.Id,
                assignedAppIdentifiers: ["code.exe", "  wt.exe  ", "CODE.EXE", ""],
                hideOtherApps: true,
                shortcut: altW);

            state = state.UpsertLogicalWorkspace(work).SetActiveLogicalWorkspace(work.Id);
            state = state with { Settings = state.Settings with { ShowWorkspaceNameInMenuBar = true } };

            store.Save(state);
            var reloaded = store.Load();

            Assert.Equal(WorkspaceState.CurrentSchemaVersion, reloaded.SchemaVersion);
            Assert.Equal("Work Desk", reloaded.CustomNameForSpace("SPACE-1"));
            Assert.Equal(alt1, reloaded.ShortcutForSpace("SPACE-1"));
            Assert.Single(reloaded.LogicalWorkspaces);
            Assert.Equal(["code.exe", "wt.exe"], reloaded.LogicalWorkspaces[0].AssignedAppIdentifiers);
            Assert.Equal(altW, reloaded.LogicalWorkspaces[0].Shortcut);
            Assert.Equal(work.Id, reloaded.ActiveLogicalWorkspaceId);
            Assert.True(reloaded.Settings.ShowWorkspaceNameInMenuBar);

            // Pruning removes stale spaceShortcuts and stale spaceNames and counts them
            var (pruned, removedCount) = reloaded.PruneWorkspaceAssignments(new HashSet<string>(StringComparer.Ordinal) { "SPACE-1" });
            Assert.Equal(1, removedCount);
            Assert.Equal(alt1, pruned.ShortcutForSpace("SPACE-1"));
            Assert.Null(pruned.ShortcutForSpace("SPACE-STALE"));

            // Deleting a layout clears LayoutId on referencing logical workspaces without deleting them
            var afterDeleteLayout = pruned.DeleteLayout(focusLayout.Id);
            Assert.NotNull(afterDeleteLayout);
            Assert.Single(afterDeleteLayout!.LogicalWorkspaces);
            Assert.Null(afterDeleteLayout.LogicalWorkspaces[0].LayoutId);

            // Deleting the active logical workspace clears ActiveLogicalWorkspaceId
            var afterDeleteWs = afterDeleteLayout.DeleteLogicalWorkspace(work.Id);
            Assert.NotNull(afterDeleteWs);
            Assert.Empty(afterDeleteWs!.LogicalWorkspaces);
            Assert.Null(afterDeleteWs.ActiveLogicalWorkspaceId);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ParseWorkspaceStateJson_ImportsVerbatimMacOSV020SchemaV3Json()
    {
        const string macOsV3 = """
        {
          "schemaVersion": 3,
          "layouts": [
            {
              "id": "11111111-1111-4111-8111-111111111111",
              "name": "2 × 4 Default",
              "columnDividers": [0.25, 0.5, 0.75],
              "rowDividers": [0.5],
              "outerMargin": 8,
              "cellGap": 8,
              "minTrackFraction": 0.08,
              "isDefault": true
            }
          ],
          "displayAssignments": {},
          "workspaceAssignments": {},
          "spaceNames": {
            "SPACE-A": "Engineering",
            "SPACE-B": "   "
          },
          "spaceShortcuts": {
            "SPACE-A": { "key": "1", "modifiers": { "option": true } }
          },
          "logicalWorkspaces": [
            {
              "id": "WS-MAC-1",
              "name": "  ",
              "symbolName": "terminal.fill",
              "layoutID": "11111111-1111-4111-8111-111111111111",
              "assignedBundleIdentifiers": ["com.apple.Terminal", "com.microsoft.VSCode"],
              "hideOtherApps": true,
              "shortcut": { "key": "w", "modifiers": { "command": true, "option": true } }
            }
          ],
          "activeLogicalWorkspaceID": "WS-MAC-1",
          "defaultLayoutID": "11111111-1111-4111-8111-111111111111",
          "settings": {
            "showWorkspaceNameInMenuBar": true
          }
        }
        """;

        var parsed = PresetSerializer.ParseWorkspaceStateJson(macOsV3);
        Assert.Equal(WorkspaceState.CurrentSchemaVersion, parsed.SchemaVersion);
        Assert.True(parsed.Settings.ShowWorkspaceNameInMenuBar);
        Assert.Equal("Engineering", parsed.CustomNameForSpace("SPACE-A"));
        Assert.Null(parsed.CustomNameForSpace("SPACE-B"));
        Assert.True(parsed.ShortcutForSpace("SPACE-A")?.Modifiers.Alt);

        Assert.Single(parsed.LogicalWorkspaces);
        var ws = parsed.LogicalWorkspaces[0];
        Assert.Equal("Workspace", ws.DisplayName);
        Assert.Equal(["com.apple.Terminal", "com.microsoft.VSCode"], ws.AssignedAppIdentifiers);
        Assert.True(ws.Shortcut?.Modifiers.Win);
        Assert.True(ws.Shortcut?.Modifiers.Alt);
        Assert.Equal("WS-MAC-1", parsed.ActiveLogicalWorkspaceId);

        // Round-trip serialization
        var roundTripped = PresetSerializer.ParseWorkspaceStateJson(PresetSerializer.SerializeWorkspaceStateJson(parsed));
        Assert.Equal(parsed.ActiveLogicalWorkspaceId, roundTripped.ActiveLogicalWorkspaceId);
        Assert.Equal(parsed.CustomNameForSpace("SPACE-A"), roundTripped.CustomNameForSpace("SPACE-A"));
        Assert.Equal(parsed.LogicalWorkspaces[0].AssignedAppIdentifiers, roundTripped.LogicalWorkspaces[0].AssignedAppIdentifiers);
    }

    [Fact]
    public void Controller_DrivesAppWorkspacesDesktopSwitchingDeduplicationAndMultiMonitorLabels()
    {
        var adapter = new WorkspaceMockAdapter();
        var ctrl = new TesserGridController(WorkspaceState.InitialDefault(), adapter);

        // Multi-monitor label orders displays left-to-right (DISPLAY-LEFT before DISPLAY-RIGHT)
        Assert.Equal("Desktop 1 · Desktop 2", ctrl.MenuBarWorkspaceLabel());

        // Custom names override generic Desktop N labels; no-op returns false
        Assert.True(ctrl.SetCustomSpaceName("desk-1", "Work"));
        Assert.False(ctrl.SetCustomSpaceName("desk-1", "Work"));
        Assert.True(ctrl.SetCustomSpaceName("desk-2", "Docs"));
        Assert.Equal("Work", ctrl.ActiveWorkspaceDisplayName("DISPLAY-LEFT"));
        Assert.Equal("Work · Docs", ctrl.MenuBarWorkspaceLabel());

        // Shortcut deduplication when creating colliding App Workspaces
        var altW = new ShortcutBinding("w", new ShortcutModifiers(Alt: true));
        var focusLayout = ctrl.State.Layouts[1];
        var work = ctrl.CreateLogicalWorkspace(
            name: "Deep Work",
            layoutId: focusLayout.Id,
            assignedAppIdentifiers: ["code.exe", "wt.exe"],
            hideOtherApps: true,
            shortcut: altW);
        var comms = ctrl.CreateLogicalWorkspace(
            name: "Comms",
            shortcut: altW); // steals altW from Deep Work

        Assert.Null(ctrl.LogicalWorkspaces.First(w => w.Id == work.Id).Shortcut);
        Assert.Equal(altW, ctrl.LogicalWorkspaces.First(w => w.Id == comms.Id).Shortcut);

        // Activating App Workspace switches layout, updates label, invokes visibility bridge, and flashes toast
        Assert.True(ctrl.ActivateLogicalWorkspace(work.Id, showFeedback: true));
        Assert.Equal(work.Id, ctrl.ActiveLogicalWorkspace?.Id);
        Assert.Equal(focusLayout.Id, ctrl.ActiveLayoutForDisplay("DISPLAY-LEFT").Id);
        Assert.Equal("Deep Work", ctrl.MenuBarWorkspaceLabel());
        Assert.Single(adapter.VisibilityCalls);
        Assert.Equal(["code.exe", "wt.exe"], adapter.VisibilityCalls[0].Assigned);
        Assert.True(adapter.VisibilityCalls[0].HideOthers);
        Assert.Contains(adapter.Toasts, t => t.Title == "Deep Work" && t.Subtitle.Contains("2 apps", StringComparison.Ordinal));

        // Failed Desktop switch preserves active App Workspace
        Assert.False(ctrl.SwitchToDesktopWorkspace("desk-missing", showFeedback: false));
        Assert.Equal(work.Id, ctrl.ActiveLogicalWorkspace?.Id);

        // Switching to Desktop clears active App Workspace and invokes adapter switch
        Assert.True(ctrl.SwitchToDesktopWorkspace("desk-2", showFeedback: true));
        Assert.Null(ctrl.ActiveLogicalWorkspace);
        Assert.Equal(["desk-missing", "desk-2"], adapter.SwitchedSpaceIds);
        // Both monitors now on desk-2 -> deduplicated to single "Docs"
        Assert.Equal("Docs", ctrl.MenuBarWorkspaceLabel());

        // Desktop shortcut assignment deduplicates against App Workspaces
        ctrl.SetSpaceShortcut("desk-1", altW);
        Assert.Equal(altW, ctrl.State.ShortcutForSpace("desk-1"));
        Assert.Null(ctrl.LogicalWorkspaces.First(w => w.Id == comms.Id).Shortcut);

        // Cross-category conflict detection
        var conflicts = ShortcutCatalog.FindAllConflicts(
        [
            new NamedShortcutEntry("action:MoveLeft", "Move Window Left", altW),
            new NamedShortcutEntry("workspace:ws1", "Workspace \"Work\"", altW),
            new NamedShortcutEntry("desktop:desk-1", "Desktop \"Work\"", altW),
        ]);
        Assert.Equal(3, conflicts.Count);
        Assert.Equal(2, conflicts["workspace:ws1"].Count);
    }
}
