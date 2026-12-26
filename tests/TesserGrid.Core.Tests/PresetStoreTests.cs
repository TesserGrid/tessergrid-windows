using TesserGrid.Core.Models;
using TesserGrid.Core.Persistence;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class PresetStoreTests
{
    [Fact]
    public void WorkspaceState_RoundTripsAllFieldsAndShortcuts()
    {
        var initial = WorkspaceState.InitialDefault();
        var custom = GridLayout.Uniform("My Studio Grid", 2, 3, outerMargin: 12, cellGap: 14, isDefault: false);
        var state = initial
            .UpsertLayout(custom)
            .AssignLayout(custom.Id, "DISPLAY1")!
            .AssignLayout(initial.Layouts[1].Id, "DISPLAY1", "desktop-guid-2")!;
        state = state with
        {
            Settings = state.Settings with
            {
                LockGridLayout = true,
                DragTrigger = DragTriggerModifier.Alt,
                SweepModifier = SweepModifier.Control,
                ExcludedAppIdentifiers = ["notepad.exe", "calc.exe"],
            },
        };

        var json = PresetSerializer.SerializeWorkspaceStateJson(state);
        var parsed = PresetSerializer.ParseWorkspaceStateJson(json);

        Assert.Equal(WorkspaceState.CurrentSchemaVersion, parsed.SchemaVersion);
        Assert.Equal(state.Layouts.Count, parsed.Layouts.Count);
        Assert.Equal(custom.Id, parsed.DisplayAssignments["DISPLAY1"]);
        Assert.Equal(initial.Layouts[1].Id, parsed.WorkspaceAssignments["DISPLAY1::desktop-guid-2"]);
        Assert.True(parsed.Settings.LockGridLayout);
        Assert.Equal(DragTriggerModifier.Alt, parsed.Settings.DragTrigger);
        Assert.Equal(SweepModifier.Control, parsed.Settings.SweepModifier);
        Assert.Equal(["notepad.exe", "calc.exe"], parsed.Settings.ExcludedAppIdentifiers);
        Assert.Equal(state.Settings.Shortcuts.Count, parsed.Settings.Shortcuts.Count);
    }

    [Fact]
    public void ImportLayoutsJson_DecodesVerbatimMacOSExportBundleAndMigratesIsDefault()
    {
        // Verbatim macOS v0.1.5 / v0.1.6 Codable export bundle JSON (without isDefault on starter + with mosaicRoot)
        const string macOsJson = """
        {
          "formatVersion": 1,
          "exportedAt": "2026-04-10T12:00:00Z",
          "layouts": [
            {
              "id": "A1B2C3D4-0000-4000-8000-000000000001",
              "name": "2 × 4 Default",
              "columnDividers": [0.25, 0.5, 0.75],
              "rowDividers": [0.5],
              "outerMargin": 8,
              "cellGap": 8,
              "minTrackFraction": 0.08
            },
            {
              "id": "A1B2C3D4-0000-4000-8000-000000000002",
              "name": "Custom Mosaic",
              "columnDividers": [],
              "rowDividers": [],
              "outerMargin": 12,
              "cellGap": 10,
              "minTrackFraction": 0.12,
              "isDefault": false,
              "mosaicRoot": {
                "split": {
                  "id": "ROOT-SPLIT",
                  "axis": "column",
                  "ratio": 0.65,
                  "first": { "leaf": { "id": "LEAF-1" } },
                  "second": {
                    "split": {
                      "id": "RIGHT-SPLIT",
                      "axis": "row",
                      "ratio": 0.5,
                      "first": { "leaf": { "id": "LEAF-2" } },
                      "second": { "leaf": { "id": "LEAF-3" } }
                    }
                  }
                }
              }
            }
          ]
        }
        """;

        var layouts = PresetSerializer.ImportLayoutsJson(macOsJson);
        Assert.Equal(2, layouts.Count);

        // Migrated isDefault = true because name matches starter preset
        Assert.True(layouts[0].IsDefault);
        Assert.Equal(4, layouts[0].ColumnCount);

        // Mosaic tree preserved verbatim
        Assert.False(layouts[1].IsDefault);
        Assert.True(layouts[1].IsMosaic);
        Assert.Equal(3, layouts[1].TileCount);

        // Re-export and re-import round-trip
        var reExported = PresetSerializer.ExportLayoutsJson(layouts);
        var roundTripped = PresetSerializer.ImportLayoutsJson(reExported);
        Assert.Equal(2, roundTripped.Count);
        Assert.True(GridLayout.LayoutsEqual(layouts[1], roundTripped[1]));
    }

    [Fact]
    public void WorkspaceAssignments_PrunesStaleVirtualDesktopOverrides()
    {
        var state = WorkspaceState.InitialDefault();
        var id0 = state.Layouts[0].Id;
        var id1 = state.Layouts[1].Id;

        state = state
            .AssignLayout(id0, "DISPLAY1", "desk-active")!
            .AssignLayout(id1, "DISPLAY1", "desk-stale-1")!
            .AssignLayout(id1, "DISPLAY2", "desk-stale-2")!;

        var known = new HashSet<string>(StringComparer.Ordinal) { "desk-active" };
        Assert.Equal(2, state.UnusedWorkspaceAssignmentCount(known));

        var (pruned, removed) = state.PruneWorkspaceAssignments(known);
        Assert.Equal(2, removed);
        Assert.Equal(0, pruned.UnusedWorkspaceAssignmentCount(known));
        Assert.True(pruned.HasWorkspaceAssignment("DISPLAY1", "desk-active"));
    }

    [Fact]
    public void ResetMethods_AreIndependentBetweenLayoutsAndSettings()
    {
        var custom = GridLayout.Uniform("Custom Only", 3, 3, isDefault: false);
        var state = WorkspaceState.InitialDefault().UpsertLayout(custom);
        state = state with { Settings = state.Settings with { LockGridLayout = true, EnableDragToSnap = false } };

        var resetSettings = state.ResetSettingsToDefaults();
        Assert.False(resetSettings.Settings.LockGridLayout);
        Assert.True(resetSettings.Settings.EnableDragToSnap);
        Assert.Contains(resetSettings.Layouts, l => l.Id == custom.Id);

        var resetLayouts = state.ResetLayoutsToDefaults();
        Assert.True(resetLayouts.Settings.LockGridLayout); // settings preserved!
        Assert.DoesNotContain(resetLayouts.Layouts, l => l.Id == custom.Id);
        Assert.Equal(7, resetLayouts.Layouts.Count);
    }

    [Fact]
    public void ShortcutCatalog_DetectsDuplicateAndFailedBindings()
    {
        var bindings = ShortcutCatalog.DefaultWindowsShortcuts();
        bindings[ShortcutAction.MoveRight] = bindings[ShortcutAction.MoveLeft];
        var failed = new HashSet<ShortcutAction> { ShortcutAction.ToggleGridEditor };

        var conflicts = ShortcutCatalog.FindConflicts(bindings, failed);
        Assert.True(conflicts.ContainsKey(ShortcutAction.MoveLeft));
        Assert.True(conflicts.ContainsKey(ShortcutAction.MoveRight));
        Assert.True(conflicts.ContainsKey(ShortcutAction.ToggleGridEditor));
    }

    [Fact]
    public void FilePresetStore_SavesAtomicallyAndBacksUpCorruptFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"tessergrid-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "state.json");
            var store = new FilePresetStore(path);

            var state = store.Load();
            Assert.True(File.Exists(path));
            Assert.Equal(7, state.Layouts.Count);

            File.WriteAllText(path, "{corrupt json");
            Assert.Throws<PresetStoreException>(() => store.Load());

            var backup = store.BackupCorruptFile(1234567890);
            Assert.NotNull(backup);
            Assert.True(File.Exists(backup!));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ParseWorkspaceStateJson_DecodesCrossPlatformLinuxMacOSAndUpgradesSchemaV1()
    {
        // Verbatim Linux/macOS v1 state JSON: no schemaVersion, excludedBundleIdentifiers, super/option/ctrl modifiers, missing isDefault
        const string crossPlatformJson = """
        {
          "layouts": [
            {
              "id": "L-STARTER",
              "name": "Focus + Stack",
              "columnDividers": [],
              "rowDividers": [],
              "outerMargin": 8,
              "cellGap": 8,
              "minTrackFraction": 0.12,
              "mosaicRoot": {
                "split": {
                  "id": "S1",
                  "axis": "column",
                  "ratio": 0.62,
                  "first": { "leaf": { "id": "A" } },
                  "second": { "leaf": { "id": "B" } }
                }
              }
            },
            {
              "id": "L-CUSTOM",
              "name": "Linux Ultrawide",
              "columnDividers": [0.25, 0.75],
              "rowDividers": [],
              "outerMargin": 6,
              "cellGap": 10,
              "minTrackFraction": 0.08,
              "mosaicRoot": null
            }
          ],
          "displayAssignments": {
            "DP-1": "L-CUSTOM",
            "DP-ORPHAN": "DELETED-LAYOUT"
          },
          "defaultLayoutID": "L-STARTER",
          "settings": {
            "dragTrigger": "command",
            "sweepModifier": "option",
            "excludedBundleIdentifiers": ["  com.apple.finder  ", "gnome-calculator"],
            "shortcuts": {
              "moveLeft": {
                "key": "Left",
                "modifiers": { "ctrl": true, "option": true }
              },
              "toggleGridEditor": {
                "key": "g",
                "modifiers": { "super": true, "shift": true }
              }
            }
          }
        }
        """;

        var state = PresetSerializer.ParseWorkspaceStateJson(crossPlatformJson);

        // Upgraded to SchemaVersion 2
        Assert.Equal(WorkspaceState.CurrentSchemaVersion, state.SchemaVersion);
        Assert.Equal(2, state.Layouts.Count);
        Assert.True(state.Layouts[0].IsDefault);  // Migrated via StarterPresetNames
        Assert.False(state.Layouts[1].IsDefault); // Custom name stays false

        // Orphaned display assignment stripped
        Assert.True(state.DisplayAssignments.ContainsKey("DP-1"));
        Assert.False(state.DisplayAssignments.ContainsKey("DP-ORPHAN"));

        // Cross-platform modifiers and excluded apps mapped cleanly
        Assert.Equal(DragTriggerModifier.Win, state.Settings.DragTrigger);
        Assert.Equal(SweepModifier.Alt, state.Settings.SweepModifier);
        Assert.Equal(["com.apple.finder", "gnome-calculator"], state.Settings.ExcludedAppIdentifiers);

        Assert.True(state.Settings.Shortcuts[ShortcutAction.MoveLeft].Modifiers.Control);
        Assert.True(state.Settings.Shortcuts[ShortcutAction.MoveLeft].Modifiers.Alt);
        Assert.True(state.Settings.Shortcuts[ShortcutAction.ToggleGridEditor].Modifiers.Win);
        Assert.True(state.Settings.Shortcuts[ShortcutAction.ToggleGridEditor].Modifiers.Shift);
    }

    [Fact]
    public void ImportLayoutsJson_AcceptsRawArrayAndRejectsEmptyInvalidAndOversizedFiles()
    {
        // Raw JSON array of layouts (supported legacy export shape)
        const string rawArrayJson = """
        [
          {
            "id": "RAW-1",
            "name": "1 × 2 Halves",
            "columnDividers": [0.5],
            "rowDividers": []
          }
        ]
        """;
        var imported = PresetSerializer.ImportLayoutsJson(rawArrayJson);
        Assert.Single(imported);
        Assert.True(imported[0].IsDefault);

        // EmptyImport error code
        var emptyBundle = Assert.Throws<PresetStoreException>(() => PresetSerializer.ImportLayoutsJson("""{"layouts":[]}"""));
        Assert.Equal(PresetStoreErrorCode.EmptyImport, emptyBundle.Code);

        var emptyArray = Assert.Throws<PresetStoreException>(() => PresetSerializer.ImportLayoutsJson("[]"));
        Assert.Equal(PresetStoreErrorCode.EmptyImport, emptyArray.Code);

        // InvalidFormat error code: malformed JSON, missing layouts, missing id/name, corrupt mosaicRoot
        Assert.Equal(PresetStoreErrorCode.InvalidFormat, Assert.Throws<PresetStoreException>(() => PresetSerializer.ImportLayoutsJson("{bad json")).Code);
        Assert.Equal(PresetStoreErrorCode.InvalidFormat, Assert.Throws<PresetStoreException>(() => PresetSerializer.ImportLayoutsJson("""{"formatVersion":1}""")).Code);
        Assert.Equal(PresetStoreErrorCode.InvalidFormat, Assert.Throws<PresetStoreException>(() => PresetSerializer.ImportLayoutsJson("""{"layouts":[{"name":"No ID"}]}""")).Code);
        Assert.Equal(PresetStoreErrorCode.InvalidFormat, Assert.Throws<PresetStoreException>(() => PresetSerializer.ImportLayoutsJson("""{"layouts":[{"id":"1","name":"Bad","mosaicRoot":"corrupt"}]}""")).Code);
        Assert.Equal(PresetStoreErrorCode.InvalidFormat, Assert.Throws<PresetStoreException>(() => PresetSerializer.ImportLayoutsJson("""{"layouts":[{"id":"1","name":"BadAxis","mosaicRoot":{"split":{"id":"s","axis":"diagonal","ratio":0.5,"first":{"leaf":{"id":"a"}},"second":{"leaf":{"id":"b"}}}}}]}""")).Code);
        Assert.Equal(PresetStoreErrorCode.InvalidFormat, Assert.Throws<PresetStoreException>(() => PresetSerializer.ParseWorkspaceStateJson("""{"schemaVersion":2}""")).Code);

        // FileTooLarge (>2MB) error code for both serializer and FilePresetStore
        var oversized = new string(' ', WorkspaceState.MaxStateFileBytes + 16);
        Assert.Equal(PresetStoreErrorCode.FileTooLarge, Assert.Throws<PresetStoreException>(() => PresetSerializer.ImportLayoutsJson(oversized)).Code);
        Assert.Equal(PresetStoreErrorCode.FileTooLarge, Assert.Throws<PresetStoreException>(() => PresetSerializer.ParseWorkspaceStateJson(oversized)).Code);

        var dir = Path.Combine(Path.GetTempPath(), $"tessergrid-size-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "huge.json");
            File.WriteAllText(path, oversized);
            var store = new FilePresetStore(path);
            var ex = Assert.Throws<PresetStoreException>(() => store.Load());
            Assert.Equal(PresetStoreErrorCode.FileTooLarge, ex.Code);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void DeleteLayout_RebindsDisplaysClearsWorkspacesAndRefusesLastRemainingLayout()
    {
        var l1 = GridLayout.Uniform("L1", 2, 2, id: "ID-1", isDefault: true);
        var l2 = GridLayout.Uniform("L2", 1, 2, id: "ID-2", isDefault: false);
        var l3 = GridLayout.Uniform("L3", 1, 3, id: "ID-3", isDefault: false);

        var state = WorkspaceState.Create(
            layouts: [l1, l2, l3],
            displayAssignments: new Dictionary<string, string> { ["D1"] = l1.Id, ["D2"] = l3.Id },
            workspaceAssignments: new Dictionary<string, string> { ["D1::ws1"] = l1.Id, ["D2::ws2"] = l3.Id },
            defaultLayoutId: l1.Id);

        // Deleting default layout l1 rebinds default & D1 to l2, clears D1::ws1, keeps D2 & D2::ws2 intact
        var afterDeleteDefault = state.DeleteLayout(l1.Id);
        Assert.NotNull(afterDeleteDefault);
        Assert.Equal(2, afterDeleteDefault!.Layouts.Count);
        Assert.Equal(l2.Id, afterDeleteDefault.DefaultLayoutId);
        Assert.Equal(l2.Id, afterDeleteDefault.DisplayAssignments["D1"]);
        Assert.Equal(l3.Id, afterDeleteDefault.DisplayAssignments["D2"]);
        Assert.False(afterDeleteDefault.HasWorkspaceAssignment("D1", "ws1"));
        Assert.True(afterDeleteDefault.HasWorkspaceAssignment("D2", "ws2"));

        // Unknown ID returns null
        Assert.Null(afterDeleteDefault.DeleteLayout("NON-EXISTENT"));

        // Delete down to 1 layout, then refuse deleting the last remaining layout
        var oneLeft = afterDeleteDefault.DeleteLayout(l3.Id);
        Assert.NotNull(oneLeft);
        Assert.Single(oneLeft!.Layouts);
        Assert.Null(oneLeft.DeleteLayout(l2.Id));
    }
}
