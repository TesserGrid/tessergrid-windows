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
}
