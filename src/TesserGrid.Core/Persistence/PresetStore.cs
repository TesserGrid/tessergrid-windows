using System.Text;
using System.Text.Json;
using TesserGrid.Core.Models;

namespace TesserGrid.Core.Persistence;

public enum PresetStoreErrorCode
{
    FileTooLarge,
    EmptyImport,
    InvalidFormat,
}

public sealed class PresetStoreException : Exception
{
    public PresetStoreErrorCode Code { get; }

    public PresetStoreException(PresetStoreErrorCode code, string message) : base(message)
    {
        Code = code;
    }
}

public sealed record WorkspaceState
{
    public const int CurrentSchemaVersion = 4;
    public const int CurrentExportFormatVersion = 1;
    public const int MaxStateFileBytes = 2 * 1024 * 1024;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public IReadOnlyList<GridLayout> Layouts { get; init; } = [];
    public IReadOnlyDictionary<string, string> DisplayAssignments { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> WorkspaceAssignments { get; init; } = new Dictionary<string, string>();
    /// <summary>Custom user-defined names for Windows Virtual Desktops keyed by <c>spaceId</c>.</summary>
    public IReadOnlyDictionary<string, string> SpaceNames { get; init; } = new Dictionary<string, string>();
    /// <summary>Custom global keyboard shortcuts for switching to specific Virtual Desktops keyed by <c>spaceId</c>.</summary>
    public IReadOnlyDictionary<string, ShortcutBinding> SpaceShortcuts { get; init; } = new Dictionary<string, ShortcutBinding>();
    /// <summary>Custom global keyboard shortcuts for moving the focused window to specific Virtual Desktops keyed by <c>spaceId</c>.</summary>
    public IReadOnlyDictionary<string, ShortcutBinding> SpaceMoveShortcuts { get; init; } = new Dictionary<string, ShortcutBinding>();
    /// <summary>User-defined named App Workspaces with optional grid layouts, assigned apps, and global hotkeys.</summary>
    public IReadOnlyList<LogicalWorkspace> LogicalWorkspaces { get; init; } = [];
    /// <summary>Currently active App Workspace ID, or <c>null</c> when operating purely per Virtual Desktop.</summary>
    public string? ActiveLogicalWorkspaceId { get; init; }
    /// <summary>Per-application auto-snap rules applied when apps launch or open new windows.</summary>
    public IReadOnlyList<WindowRule> WindowRules { get; init; } = [];
    public string DefaultLayoutId { get; init; } = "";
    public AppSettings Settings { get; init; } = AppSettings.CreateDefault();

    public static string WorkspaceAssignmentKey(string displayId, string spaceId) => $"{displayId}::{spaceId}";

    public static string? ExtractSpaceIdFromWorkspaceKey(string key)
    {
        var idx = key.LastIndexOf("::", StringComparison.Ordinal);
        if (idx < 0 || idx + 2 >= key.Length) return null;
        return key[(idx + 2)..];
    }

    public static WorkspaceState Create(
        IReadOnlyList<GridLayout>? layouts = null,
        IReadOnlyDictionary<string, string>? displayAssignments = null,
        IReadOnlyDictionary<string, string>? workspaceAssignments = null,
        string? defaultLayoutId = null,
        AppSettings? settings = null,
        int schemaVersion = CurrentSchemaVersion,
        IReadOnlyDictionary<string, string>? spaceNames = null,
        IReadOnlyDictionary<string, ShortcutBinding>? spaceShortcuts = null,
        IReadOnlyList<LogicalWorkspace>? logicalWorkspaces = null,
        string? activeLogicalWorkspaceId = null,
        IReadOnlyDictionary<string, ShortcutBinding>? spaceMoveShortcuts = null,
        IReadOnlyList<WindowRule>? windowRules = null)
    {
        var nonEmpty = layouts is { Count: > 0 } ? layouts.ToList() : GridLayout.StarterPresets();
        var validIds = new HashSet<string>(nonEmpty.Select(l => l.Id), StringComparer.Ordinal);
        var resolvedDefault = !string.IsNullOrWhiteSpace(defaultLayoutId) && validIds.Contains(defaultLayoutId)
            ? defaultLayoutId
            : nonEmpty[0].Id;

        var cleanDisplays = new Dictionary<string, string>(StringComparer.Ordinal);
        if (displayAssignments is not null)
        {
            foreach (var (k, v) in displayAssignments)
            {
                if (validIds.Contains(v)) cleanDisplays[k] = v;
            }
        }

        var cleanWorkspaces = new Dictionary<string, string>(StringComparer.Ordinal);
        if (workspaceAssignments is not null)
        {
            foreach (var (k, v) in workspaceAssignments)
            {
                if (validIds.Contains(v)) cleanWorkspaces[k] = v;
            }
        }

        var cleanSpaceNames = new Dictionary<string, string>(StringComparer.Ordinal);
        if (spaceNames is not null)
        {
            foreach (var (k, v) in spaceNames)
            {
                var trimmed = v?.Trim();
                if (!string.IsNullOrEmpty(k) && !string.IsNullOrEmpty(trimmed))
                {
                    cleanSpaceNames[k] = trimmed;
                }
            }
        }

        var cleanSpaceShortcuts = new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        if (spaceShortcuts is not null)
        {
            foreach (var (k, v) in spaceShortcuts)
            {
                if (!string.IsNullOrEmpty(k) &&
                    v is not null &&
                    !string.IsNullOrWhiteSpace(v.Key) &&
                    v.Modifiers.HasAny)
                {
                    cleanSpaceShortcuts[k] = v;
                }
            }
        }

        var cleanSpaceMoveShortcuts = new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        if (spaceMoveShortcuts is not null)
        {
            foreach (var (k, v) in spaceMoveShortcuts)
            {
                if (!string.IsNullOrEmpty(k) &&
                    v is not null &&
                    !string.IsNullOrWhiteSpace(v.Key) &&
                    v.Modifiers.HasAny)
                {
                    cleanSpaceMoveShortcuts[k] = v;
                }
            }
        }

        var cleanLogicalWorkspaces = new List<LogicalWorkspace>();
        if (logicalWorkspaces is not null)
        {
            foreach (var ws in logicalWorkspaces)
            {
                var normalized = LogicalWorkspace.Create(
                    name: ws.Name,
                    id: ws.Id,
                    symbolName: ws.SymbolName,
                    layoutId: ws.LayoutId is not null && validIds.Contains(ws.LayoutId) ? ws.LayoutId : null,
                    assignedAppIdentifiers: ws.AssignedAppIdentifiers,
                    hideOtherApps: ws.HideOtherApps,
                    shortcut: ws.Shortcut,
                    moveWindowShortcut: ws.MoveWindowShortcut);
                cleanLogicalWorkspaces.Add(normalized);
            }
        }

        var cleanWindowRules = new List<WindowRule>();
        if (windowRules is not null)
        {
            foreach (var rule in windowRules)
            {
                var normalized = WindowRule.Create(
                    appIdentifier: rule.AppIdentifier,
                    id: rule.Id,
                    windowTitleContains: rule.WindowTitleContains,
                    tileIndex: rule.TileIndex,
                    layoutId: rule.LayoutId is not null && validIds.Contains(rule.LayoutId) ? rule.LayoutId : null,
                    displayId: rule.DisplayId,
                    isEnabled: rule.IsEnabled);
                if (!string.IsNullOrEmpty(normalized.AppIdentifier))
                {
                    cleanWindowRules.Add(normalized);
                }
            }
        }

        var resolvedActiveLogicalId = !string.IsNullOrWhiteSpace(activeLogicalWorkspaceId) &&
                                      cleanLogicalWorkspaces.Any(w => string.Equals(w.Id, activeLogicalWorkspaceId, StringComparison.Ordinal))
            ? activeLogicalWorkspaceId
            : null;

        return new WorkspaceState
        {
            SchemaVersion = Math.Max(schemaVersion, CurrentSchemaVersion),
            Layouts = nonEmpty,
            DisplayAssignments = cleanDisplays,
            WorkspaceAssignments = cleanWorkspaces,
            SpaceNames = cleanSpaceNames,
            SpaceShortcuts = cleanSpaceShortcuts,
            SpaceMoveShortcuts = cleanSpaceMoveShortcuts,
            LogicalWorkspaces = cleanLogicalWorkspaces,
            ActiveLogicalWorkspaceId = resolvedActiveLogicalId,
            WindowRules = cleanWindowRules,
            DefaultLayoutId = resolvedDefault,
            Settings = settings ?? AppSettings.CreateDefault(),
        };
    }

    public static WorkspaceState InitialDefault()
    {
        var presets = GridLayout.StarterPresets();
        return Create(layouts: presets, defaultLayoutId: presets[0].Id, settings: AppSettings.CreateDefault());
    }

    public string? CustomNameForSpace(string spaceId)
    {
        if (string.IsNullOrEmpty(spaceId)) return null;
        if (!SpaceNames.TryGetValue(spaceId, out var raw)) return null;
        var trimmed = raw.Trim();
        return trimmed.Length > 0 ? trimmed : null;
    }

    public WorkspaceState SetCustomSpaceName(string spaceId, string? rawName)
    {
        if (string.IsNullOrEmpty(spaceId)) return this;
        var trimmed = rawName?.Trim() ?? string.Empty;
        var next = new Dictionary<string, string>(SpaceNames, StringComparer.Ordinal);
        if (trimmed.Length == 0)
        {
            if (!next.Remove(spaceId)) return this;
        }
        else
        {
            if (next.TryGetValue(spaceId, out var existing) && string.Equals(existing, trimmed, StringComparison.Ordinal))
            {
                return this;
            }
            next[spaceId] = trimmed;
        }
        return this with { SpaceNames = next };
    }

    public ShortcutBinding? ShortcutForSpace(string spaceId) =>
        !string.IsNullOrEmpty(spaceId) && SpaceShortcuts.TryGetValue(spaceId, out var binding)
            ? binding
            : null;

    public WorkspaceState SetSpaceShortcut(string spaceId, ShortcutBinding? binding)
    {
        if (string.IsNullOrEmpty(spaceId)) return this;
        var next = new Dictionary<string, ShortcutBinding>(SpaceShortcuts, StringComparer.Ordinal);
        if (binding is not null && !string.IsNullOrWhiteSpace(binding.Key) && binding.Modifiers.HasAny)
        {
            next[spaceId] = binding;
        }
        else
        {
            if (!next.Remove(spaceId)) return this;
        }
        return this with { SpaceShortcuts = next };
    }

    public ShortcutBinding? MoveShortcutForSpace(string spaceId) =>
        !string.IsNullOrEmpty(spaceId) && SpaceMoveShortcuts.TryGetValue(spaceId, out var binding)
            ? binding
            : null;

    public WorkspaceState SetSpaceMoveShortcut(string spaceId, ShortcutBinding? binding)
    {
        if (string.IsNullOrEmpty(spaceId)) return this;
        var next = new Dictionary<string, ShortcutBinding>(SpaceMoveShortcuts, StringComparer.Ordinal);
        if (binding is not null && !string.IsNullOrWhiteSpace(binding.Key) && binding.Modifiers.HasAny)
        {
            next[spaceId] = binding;
        }
        else
        {
            if (!next.Remove(spaceId)) return this;
        }
        return this with { SpaceMoveShortcuts = next };
    }

    public WorkspaceState UpsertWindowRule(WindowRule rule)
    {
        var validLayoutId = !string.IsNullOrWhiteSpace(rule.LayoutId) &&
                            Layouts.Any(l => string.Equals(l.Id, rule.LayoutId, StringComparison.Ordinal))
            ? rule.LayoutId
            : null;
        var sanitized = WindowRule.Create(
            appIdentifier: rule.AppIdentifier,
            id: rule.Id,
            windowTitleContains: rule.WindowTitleContains,
            tileIndex: rule.TileIndex,
            layoutId: validLayoutId,
            displayId: rule.DisplayId,
            isEnabled: rule.IsEnabled);
        if (string.IsNullOrEmpty(sanitized.AppIdentifier)) return this;

        var list = WindowRules.ToList();
        var idx = list.FindIndex(r => string.Equals(r.Id, sanitized.Id, StringComparison.Ordinal));
        if (idx >= 0) list[idx] = sanitized;
        else list.Add(sanitized);
        return this with { WindowRules = list };
    }

    public WorkspaceState? DeleteWindowRule(string id)
    {
        if (!WindowRules.Any(r => string.Equals(r.Id, id, StringComparison.Ordinal))) return null;
        return this with
        {
            WindowRules = WindowRules.Where(r => !string.Equals(r.Id, id, StringComparison.Ordinal)).ToList(),
        };
    }

    public WindowRule? MatchingWindowRule(string? appIdentifier, string? windowTitle)
    {
        var matches = WindowRules.Where(r => r.Matches(appIdentifier, windowTitle)).ToList();
        return matches.FirstOrDefault(r => r.WindowTitleContains is not null) ?? matches.FirstOrDefault();
    }

    public WorkspaceState SeedMissingDefaultShortcuts()
    {
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in Settings.Shortcuts.Values) claimed.Add(b.CanonicalKey());
        foreach (var ws in LogicalWorkspaces)
        {
            if (ws.Shortcut is not null) claimed.Add(ws.Shortcut.CanonicalKey());
            if (ws.MoveWindowShortcut is not null) claimed.Add(ws.MoveWindowShortcut.CanonicalKey());
        }
        foreach (var b in SpaceShortcuts.Values) claimed.Add(b.CanonicalKey());
        foreach (var b in SpaceMoveShortcuts.Values) claimed.Add(b.CanonicalKey());

        var defaults = ShortcutCatalog.DefaultWindowsShortcuts();
        var nextShortcuts = new Dictionary<ShortcutAction, ShortcutBinding>(Settings.Shortcuts);
        var changed = false;

        foreach (var action in ShortcutCatalog.AllActions)
        {
            if (nextShortcuts.ContainsKey(action) || Settings.ClearedShortcutActions.Contains(action)) continue;
            if (!defaults.TryGetValue(action, out var defBinding)) continue;
            var sig = defBinding.CanonicalKey();
            if (!claimed.Add(sig)) continue;
            nextShortcuts[action] = defBinding;
            changed = true;
        }

        return changed
            ? this with { Settings = Settings with { Shortcuts = nextShortcuts } }
            : this;
    }

    public (WorkspaceState State, int ProcessedCount) MergeImportedLayouts(IReadOnlyList<GridLayout> imported)
    {
        var list = Layouts.ToList();
        var processed = 0;
        foreach (var layout in imported)
        {
            var exactIdx = list.FindIndex(l => string.Equals(l.Id, layout.Id, StringComparison.Ordinal));
            if (exactIdx >= 0)
            {
                list[exactIdx] = layout;
                processed++;
            }
            else if (layout.IsDefault)
            {
                var defIdx = list.FindIndex(l => l.IsDefault && string.Equals(l.Name, layout.Name, StringComparison.Ordinal));
                if (defIdx >= 0)
                {
                    var existing = list[defIdx];
                    list[defIdx] = new GridLayout(
                        existing.Id,
                        existing.Name,
                        layout.ColumnDividers,
                        layout.RowDividers,
                        layout.OuterMargin,
                        layout.CellGap,
                        layout.MinTrackFraction,
                        layout.MosaicRoot,
                        isDefault: true);
                }
                else
                {
                    list.Add(layout);
                }
                processed++;
            }
            else
            {
                list.Add(layout);
                processed++;
            }
        }
        return (processed > 0 ? this with { Layouts = list } : this, processed);
    }

    public string UniqueLayoutName(string baseName)
    {
        var existing = new HashSet<string>(Layouts.Select(l => l.Name), StringComparer.Ordinal);
        if (!existing.Contains(baseName)) return baseName;
        var suffix = 2;
        while (existing.Contains($"{baseName} {suffix}")) suffix++;
        return $"{baseName} {suffix}";
    }

    public WorkspaceState UpsertLogicalWorkspace(LogicalWorkspace workspace)
    {
        var validLayoutId = !string.IsNullOrWhiteSpace(workspace.LayoutId) &&
                            Layouts.Any(l => string.Equals(l.Id, workspace.LayoutId, StringComparison.Ordinal))
            ? workspace.LayoutId
            : null;
        var sanitized = LogicalWorkspace.Create(
            name: workspace.Name,
            id: workspace.Id,
            symbolName: workspace.SymbolName,
            layoutId: validLayoutId,
            assignedAppIdentifiers: workspace.AssignedAppIdentifiers,
            hideOtherApps: workspace.HideOtherApps,
            shortcut: workspace.Shortcut,
            moveWindowShortcut: workspace.MoveWindowShortcut);

        var list = LogicalWorkspaces.ToList();
        var idx = list.FindIndex(w => string.Equals(w.Id, sanitized.Id, StringComparison.Ordinal));
        if (idx >= 0) list[idx] = sanitized;
        else list.Add(sanitized);
        return this with { LogicalWorkspaces = list };
    }

    public WorkspaceState? DeleteLogicalWorkspace(string id)
    {
        if (!LogicalWorkspaces.Any(w => string.Equals(w.Id, id, StringComparison.Ordinal))) return null;
        var nextList = LogicalWorkspaces.Where(w => !string.Equals(w.Id, id, StringComparison.Ordinal)).ToList();
        var nextActive = string.Equals(ActiveLogicalWorkspaceId, id, StringComparison.Ordinal)
            ? null
            : ActiveLogicalWorkspaceId;
        return this with
        {
            LogicalWorkspaces = nextList,
            ActiveLogicalWorkspaceId = nextActive,
        };
    }

    public WorkspaceState SetActiveLogicalWorkspace(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return ActiveLogicalWorkspaceId is null ? this : this with { ActiveLogicalWorkspaceId = null };
        }
        if (!LogicalWorkspaces.Any(w => string.Equals(w.Id, id, StringComparison.Ordinal))) return this;
        return string.Equals(ActiveLogicalWorkspaceId, id, StringComparison.Ordinal)
            ? this
            : this with { ActiveLogicalWorkspaceId = id };
    }

    public WorkspaceState RemoveDuplicateShortcuts(
        ShortcutBinding binding,
        ShortcutAction? excludingAction = null,
        string? excludingWorkspaceId = null,
        string? excludingSpaceId = null,
        string? excludingWorkspaceMoveId = null,
        string? excludingSpaceMoveId = null)
    {
        var shortcutsChanged = false;
        var nextShortcuts = new Dictionary<ShortcutAction, ShortcutBinding>(Settings.Shortcuts);
        foreach (var action in ShortcutCatalog.AllActions)
        {
            if (excludingAction.HasValue && action == excludingAction.Value) continue;
            if (nextShortcuts.TryGetValue(action, out var existing) &&
                ShortcutBinding.BindingsEqual(existing, binding))
            {
                nextShortcuts.Remove(action);
                shortcutsChanged = true;
            }
        }

        var workspacesChanged = false;
        var nextWorkspaces = new List<LogicalWorkspace>(LogicalWorkspaces.Count);
        foreach (var ws in LogicalWorkspaces)
        {
            var nextSwitch = ws.Shortcut;
            var nextMove = ws.MoveWindowShortcut;
            if (!string.Equals(ws.Id, excludingWorkspaceId, StringComparison.Ordinal) &&
                nextSwitch is not null &&
                ShortcutBinding.BindingsEqual(nextSwitch, binding))
            {
                nextSwitch = null;
                workspacesChanged = true;
            }
            if (!string.Equals(ws.Id, excludingWorkspaceMoveId, StringComparison.Ordinal) &&
                nextMove is not null &&
                ShortcutBinding.BindingsEqual(nextMove, binding))
            {
                nextMove = null;
                workspacesChanged = true;
            }
            nextWorkspaces.Add(nextSwitch != ws.Shortcut || nextMove != ws.MoveWindowShortcut
                ? ws with { Shortcut = nextSwitch, MoveWindowShortcut = nextMove }
                : ws);
        }

        var spacesChanged = false;
        var nextSpaceShortcuts = new Dictionary<string, ShortcutBinding>(SpaceShortcuts, StringComparer.Ordinal);
        foreach (var (spaceId, existing) in SpaceShortcuts)
        {
            if (string.Equals(spaceId, excludingSpaceId, StringComparison.Ordinal)) continue;
            if (ShortcutBinding.BindingsEqual(existing, binding))
            {
                nextSpaceShortcuts.Remove(spaceId);
                spacesChanged = true;
            }
        }

        var spaceMovesChanged = false;
        var nextSpaceMoveShortcuts = new Dictionary<string, ShortcutBinding>(SpaceMoveShortcuts, StringComparer.Ordinal);
        foreach (var (spaceId, existing) in SpaceMoveShortcuts)
        {
            if (string.Equals(spaceId, excludingSpaceMoveId, StringComparison.Ordinal)) continue;
            if (ShortcutBinding.BindingsEqual(existing, binding))
            {
                nextSpaceMoveShortcuts.Remove(spaceId);
                spaceMovesChanged = true;
            }
        }

        if (!shortcutsChanged && !workspacesChanged && !spacesChanged && !spaceMovesChanged) return this;
        return this with
        {
            Settings = shortcutsChanged ? Settings with { Shortcuts = nextShortcuts } : Settings,
            LogicalWorkspaces = workspacesChanged ? nextWorkspaces : LogicalWorkspaces,
            SpaceShortcuts = spacesChanged ? nextSpaceShortcuts : SpaceShortcuts,
            SpaceMoveShortcuts = spaceMovesChanged ? nextSpaceMoveShortcuts : SpaceMoveShortcuts,
        };
    }

    public bool HasWorkspaceAssignment(string displayId, string spaceId)
    {
        var key = WorkspaceAssignmentKey(displayId, spaceId);
        return WorkspaceAssignments.TryGetValue(key, out var assignedId) &&
               Layouts.Any(l => string.Equals(l.Id, assignedId, StringComparison.Ordinal));
    }

    public GridLayout ResolveLayoutForWorkspace(string displayId, string? spaceId = null)
    {
        if (!string.IsNullOrWhiteSpace(spaceId))
        {
            var key = WorkspaceAssignmentKey(displayId, spaceId);
            if (WorkspaceAssignments.TryGetValue(key, out var wsLayoutId))
            {
                var found = Layouts.FirstOrDefault(l => string.Equals(l.Id, wsLayoutId, StringComparison.Ordinal));
                if (found is not null) return found;
            }
        }

        if (DisplayAssignments.TryGetValue(displayId, out var dispLayoutId))
        {
            var found = Layouts.FirstOrDefault(l => string.Equals(l.Id, dispLayoutId, StringComparison.Ordinal));
            if (found is not null) return found;
        }

        return Layouts.FirstOrDefault(l => string.Equals(l.Id, DefaultLayoutId, StringComparison.Ordinal))
               ?? Layouts[0];
    }

    public WorkspaceState? AssignLayout(string layoutId, string displayId, string? spaceId = null)
    {
        if (!Layouts.Any(l => string.Equals(l.Id, layoutId, StringComparison.Ordinal))) return null;
        if (!string.IsNullOrWhiteSpace(spaceId))
        {
            var next = new Dictionary<string, string>(WorkspaceAssignments, StringComparer.Ordinal)
            {
                [WorkspaceAssignmentKey(displayId, spaceId)] = layoutId,
            };
            return this with { WorkspaceAssignments = next };
        }
        var nextDisplays = new Dictionary<string, string>(DisplayAssignments, StringComparer.Ordinal)
        {
            [displayId] = layoutId,
        };
        return this with { DisplayAssignments = nextDisplays };
    }

    public WorkspaceState ClearWorkspaceAssignment(string displayId, string spaceId)
    {
        var key = WorkspaceAssignmentKey(displayId, spaceId);
        if (!WorkspaceAssignments.ContainsKey(key)) return this;
        var next = new Dictionary<string, string>(WorkspaceAssignments, StringComparer.Ordinal);
        next.Remove(key);
        return this with { WorkspaceAssignments = next };
    }

    public int UnusedWorkspaceAssignmentCount(IReadOnlySet<string> knownSpaceIds)
    {
        if (knownSpaceIds.Count == 0) return 0;
        var count = 0;
        foreach (var key in WorkspaceAssignments.Keys)
        {
            var spaceId = ExtractSpaceIdFromWorkspaceKey(key);
            if (spaceId is not null && !knownSpaceIds.Contains(spaceId))
            {
                count++;
            }
        }
        foreach (var spaceId in SpaceNames.Keys)
        {
            if (!knownSpaceIds.Contains(spaceId))
            {
                count++;
            }
        }
        foreach (var spaceId in SpaceShortcuts.Keys)
        {
            if (!knownSpaceIds.Contains(spaceId))
            {
                count++;
            }
        }
        foreach (var spaceId in SpaceMoveShortcuts.Keys)
        {
            if (!knownSpaceIds.Contains(spaceId))
            {
                count++;
            }
        }
        return count;
    }

    public (WorkspaceState State, int Removed) PruneWorkspaceAssignments(IReadOnlySet<string> keepingSpaceIds)
    {
        if (keepingSpaceIds.Count == 0) return (this, 0);
        var next = new Dictionary<string, string>(StringComparer.Ordinal);
        var removedAssignments = 0;
        foreach (var (key, layoutId) in WorkspaceAssignments)
        {
            var spaceId = ExtractSpaceIdFromWorkspaceKey(key);
            if (spaceId is not null && keepingSpaceIds.Contains(spaceId))
            {
                next[key] = layoutId;
            }
            else
            {
                removedAssignments++;
            }
        }

        var nextSpaceNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var prunedNames = 0;
        foreach (var (spaceId, name) in SpaceNames)
        {
            if (keepingSpaceIds.Contains(spaceId)) nextSpaceNames[spaceId] = name;
            else prunedNames++;
        }

        var nextSpaceShortcuts = new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        var prunedShortcuts = 0;
        foreach (var (spaceId, binding) in SpaceShortcuts)
        {
            if (keepingSpaceIds.Contains(spaceId)) nextSpaceShortcuts[spaceId] = binding;
            else prunedShortcuts++;
        }

        var nextSpaceMoveShortcuts = new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        var prunedMoveShortcuts = 0;
        foreach (var (spaceId, binding) in SpaceMoveShortcuts)
        {
            if (keepingSpaceIds.Contains(spaceId)) nextSpaceMoveShortcuts[spaceId] = binding;
            else prunedMoveShortcuts++;
        }

        var totalRemoved = removedAssignments + prunedNames + prunedShortcuts + prunedMoveShortcuts;
        return totalRemoved > 0
            ? (this with
            {
                WorkspaceAssignments = next,
                SpaceNames = nextSpaceNames,
                SpaceShortcuts = nextSpaceShortcuts,
                SpaceMoveShortcuts = nextSpaceMoveShortcuts,
            }, totalRemoved)
            : (this, 0);
    }

    public WorkspaceState UpsertLayout(GridLayout layout)
    {
        var list = Layouts.ToList();
        var idx = list.FindIndex(l => string.Equals(l.Id, layout.Id, StringComparison.Ordinal));
        if (idx >= 0) list[idx] = layout;
        else list.Add(layout);
        return this with { Layouts = list };
    }

    public WorkspaceState? DeleteLayout(string id)
    {
        if (Layouts.Count <= 1) return null;
        if (!Layouts.Any(l => string.Equals(l.Id, id, StringComparison.Ordinal))) return null;

        var nextLayouts = Layouts.Where(l => !string.Equals(l.Id, id, StringComparison.Ordinal)).ToList();
        var nextDefault = string.Equals(DefaultLayoutId, id, StringComparison.Ordinal)
            ? nextLayouts[0].Id
            : DefaultLayoutId;

        var nextDisplays = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (dispId, assignedId) in DisplayAssignments)
        {
            nextDisplays[dispId] = string.Equals(assignedId, id, StringComparison.Ordinal) ? nextDefault : assignedId;
        }

        var nextWorkspaces = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, assignedId) in WorkspaceAssignments)
        {
            if (!string.Equals(assignedId, id, StringComparison.Ordinal))
            {
                nextWorkspaces[key] = assignedId;
            }
        }

        var nextLogical = LogicalWorkspaces
            .Select(w => string.Equals(w.LayoutId, id, StringComparison.Ordinal) ? w with { LayoutId = null } : w)
            .ToList();
        var nextRules = WindowRules
            .Select(r => string.Equals(r.LayoutId, id, StringComparison.Ordinal) ? r with { LayoutId = null } : r)
            .ToList();

        return this with
        {
            Layouts = nextLayouts,
            DefaultLayoutId = nextDefault,
            DisplayAssignments = nextDisplays,
            WorkspaceAssignments = nextWorkspaces,
            LogicalWorkspaces = nextLogical,
            WindowRules = nextRules,
        };
    }

    public WorkspaceState ResetLayoutsToDefaults()
    {
        var presets = GridLayout.StarterPresets();
        var validIds = new HashSet<string>(presets.Select(p => p.Id), StringComparer.Ordinal);
        var nextLogical = LogicalWorkspaces
            .Select(w => w.LayoutId is not null && !validIds.Contains(w.LayoutId) ? w with { LayoutId = null } : w)
            .ToList();
        var nextRules = WindowRules
            .Select(r => r.LayoutId is not null && !validIds.Contains(r.LayoutId) ? r with { LayoutId = null } : r)
            .ToList();
        return this with
        {
            Layouts = presets,
            DefaultLayoutId = presets[0].Id,
            DisplayAssignments = new Dictionary<string, string>(StringComparer.Ordinal),
            WorkspaceAssignments = new Dictionary<string, string>(StringComparer.Ordinal),
            LogicalWorkspaces = nextLogical,
            WindowRules = nextRules,
        };
    }

    public WorkspaceState ResetSettingsToDefaults()
    {
        var defaults = AppSettings.CreateDefault();
        var next = this with { Settings = defaults };
        foreach (var (action, binding) in defaults.Shortcuts)
        {
            next = next.RemoveDuplicateShortcuts(binding, excludingAction: action);
        }
        return next;
    }
}

public static class PresetSerializer
{
    private static void CheckByteSize(string jsonText)
    {
        var byteCount = Encoding.UTF8.GetByteCount(jsonText);
        if (byteCount > WorkspaceState.MaxStateFileBytes)
        {
            throw new PresetStoreException(
                PresetStoreErrorCode.FileTooLarge,
                $"File size ({byteCount} bytes) exceeds safety limit ({WorkspaceState.MaxStateFileBytes} bytes).");
        }
    }

    public static string SerializeWorkspaceStateJson(WorkspaceState state)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", state.SchemaVersion);
            writer.WritePropertyName("layouts");
            WriteLayoutArray(writer, state.Layouts);

            writer.WriteStartObject("displayAssignments");
            foreach (var (k, v) in state.DisplayAssignments) writer.WriteString(k, v);
            writer.WriteEndObject();

            writer.WriteStartObject("workspaceAssignments");
            foreach (var (k, v) in state.WorkspaceAssignments) writer.WriteString(k, v);
            writer.WriteEndObject();

            writer.WriteStartObject("spaceNames");
            foreach (var (k, v) in state.SpaceNames) writer.WriteString(k, v);
            writer.WriteEndObject();

            writer.WriteStartObject("spaceShortcuts");
            foreach (var (k, binding) in state.SpaceShortcuts)
            {
                writer.WritePropertyName(k);
                WriteShortcutBinding(writer, binding);
            }
            writer.WriteEndObject();

            writer.WriteStartObject("spaceMoveShortcuts");
            foreach (var (k, binding) in state.SpaceMoveShortcuts)
            {
                writer.WritePropertyName(k);
                WriteShortcutBinding(writer, binding);
            }
            writer.WriteEndObject();

            writer.WriteStartArray("logicalWorkspaces");
            foreach (var ws in state.LogicalWorkspaces)
            {
                writer.WriteStartObject();
                writer.WriteString("id", ws.Id);
                writer.WriteString("name", ws.Name);
                writer.WriteString("symbolName", ws.SymbolName);
                if (ws.LayoutId is not null) writer.WriteString("layoutID", ws.LayoutId);
                else writer.WriteNull("layoutID");

                writer.WriteStartArray("assignedAppIdentifiers");
                foreach (var app in ws.AssignedAppIdentifiers) writer.WriteStringValue(app);
                writer.WriteEndArray();

                writer.WriteBoolean("hideOtherApps", ws.HideOtherApps);
                if (ws.Shortcut is not null)
                {
                    writer.WritePropertyName("shortcut");
                    WriteShortcutBinding(writer, ws.Shortcut);
                }
                else
                {
                    writer.WriteNull("shortcut");
                }
                if (ws.MoveWindowShortcut is not null)
                {
                    writer.WritePropertyName("moveWindowShortcut");
                    WriteShortcutBinding(writer, ws.MoveWindowShortcut);
                }
                else
                {
                    writer.WriteNull("moveWindowShortcut");
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            if (state.ActiveLogicalWorkspaceId is not null)
                writer.WriteString("activeLogicalWorkspaceID", state.ActiveLogicalWorkspaceId);
            else
                writer.WriteNull("activeLogicalWorkspaceID");

            writer.WriteStartArray("windowRules");
            foreach (var rule in state.WindowRules)
            {
                writer.WriteStartObject();
                writer.WriteString("id", rule.Id);
                writer.WriteString("appIdentifier", rule.AppIdentifier);
                if (rule.WindowTitleContains is not null) writer.WriteString("windowTitleContains", rule.WindowTitleContains);
                else writer.WriteNull("windowTitleContains");
                writer.WriteNumber("tileIndex", rule.TileIndex);
                if (rule.LayoutId is not null) writer.WriteString("layoutID", rule.LayoutId);
                else writer.WriteNull("layoutID");
                if (rule.DisplayId is not null) writer.WriteString("displayID", rule.DisplayId);
                else writer.WriteNull("displayID");
                writer.WriteBoolean("isEnabled", rule.IsEnabled);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteString("defaultLayoutID", state.DefaultLayoutId);
            writer.WritePropertyName("settings");
            WriteSettings(writer, state.Settings);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    public static WorkspaceState ParseWorkspaceStateJson(string jsonText)
    {
        CheckByteSize(jsonText);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(jsonText);
        }
        catch (Exception ex)
        {
            throw new PresetStoreException(PresetStoreErrorCode.InvalidFormat, $"Invalid JSON: {ex.Message}");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("layouts", out var layoutsEl))
            {
                throw new PresetStoreException(PresetStoreErrorCode.InvalidFormat, "Workspace state JSON is missing valid layouts.");
            }
            var layouts = DecodeLayoutArray(layoutsEl)
                ?? throw new PresetStoreException(PresetStoreErrorCode.InvalidFormat, "Invalid layouts array.");

            var schemaVersion = root.TryGetProperty("schemaVersion", out var sv) && sv.ValueKind == JsonValueKind.Number && sv.TryGetInt32(out var parsedSchema)
                ? parsedSchema
                : 1;
            var defaultLayoutId = root.TryGetProperty("defaultLayoutID", out var defEl) && defEl.ValueKind == JsonValueKind.String
                ? defEl.GetString()
                : null;
            var displayAssignments = root.TryGetProperty("displayAssignments", out var da)
                ? DecodeStringMap(da)
                : new Dictionary<string, string>();
            var workspaceAssignments = root.TryGetProperty("workspaceAssignments", out var wa)
                ? DecodeStringMap(wa)
                : new Dictionary<string, string>();
            var spaceNames = root.TryGetProperty("spaceNames", out var sn)
                ? DecodeStringMap(sn)
                : new Dictionary<string, string>();
            var spaceShortcuts = root.TryGetProperty("spaceShortcuts", out var ss)
                ? DecodeShortcutMap(ss)
                : new Dictionary<string, ShortcutBinding>();
            var spaceMoveShortcuts = root.TryGetProperty("spaceMoveShortcuts", out var sms)
                ? DecodeShortcutMap(sms)
                : new Dictionary<string, ShortcutBinding>();
            var logicalWorkspaces = root.TryGetProperty("logicalWorkspaces", out var lw)
                ? DecodeLogicalWorkspaceArray(lw)
                : [];
            var activeLogicalWorkspaceId = root.TryGetProperty("activeLogicalWorkspaceID", out var alw) && alw.ValueKind == JsonValueKind.String
                ? alw.GetString()
                : null;
            var windowRules = root.TryGetProperty("windowRules", out var wr)
                ? DecodeWindowRuleArray(wr)
                : [];
            var settings = root.TryGetProperty("settings", out var sEl)
                ? DecodeSettings(sEl)
                : AppSettings.CreateDefault();

            var created = WorkspaceState.Create(
                layouts,
                displayAssignments,
                workspaceAssignments,
                defaultLayoutId,
                settings,
                schemaVersion,
                spaceNames,
                spaceShortcuts,
                logicalWorkspaces,
                activeLogicalWorkspaceId,
                spaceMoveShortcuts,
                windowRules);
            if (schemaVersion < WorkspaceState.CurrentSchemaVersion)
            {
                created = created.SeedMissingDefaultShortcuts();
            }
            return created;
        }
    }

    public static string ExportLayoutsJson(IReadOnlyList<GridLayout> layouts, DateTimeOffset? exportedAt = null)
    {
        var stamp = (exportedAt ?? DateTimeOffset.UtcNow).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", WorkspaceState.CurrentExportFormatVersion);
            writer.WriteString("exportedAt", stamp);
            writer.WritePropertyName("layouts");
            WriteLayoutArray(writer, layouts);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    public static List<GridLayout> ImportLayoutsJson(string jsonText)
    {
        CheckByteSize(jsonText);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(jsonText);
        }
        catch (Exception ex)
        {
            throw new PresetStoreException(PresetStoreErrorCode.InvalidFormat, $"Invalid JSON: {ex.Message}");
        }

        using (doc)
        {
            List<GridLayout>? layouts = null;
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                layouts = DecodeLayoutArray(doc.RootElement);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                     doc.RootElement.TryGetProperty("layouts", out var arr))
            {
                layouts = DecodeLayoutArray(arr);
            }

            if (layouts is null)
            {
                throw new PresetStoreException(PresetStoreErrorCode.InvalidFormat, "Unrecognized TesserGrid layouts file format.");
            }
            if (layouts.Count == 0)
            {
                throw new PresetStoreException(PresetStoreErrorCode.EmptyImport, "The selected file does not contain any grid layouts.");
            }
            return layouts;
        }
    }

    private static void WriteLayoutArray(Utf8JsonWriter writer, IReadOnlyList<GridLayout> layouts)
    {
        var splitConverter = new SplitNodeJsonConverter();
        var opts = new JsonSerializerOptions();
        writer.WriteStartArray();
        foreach (var layout in layouts)
        {
            writer.WriteStartObject();
            writer.WriteString("id", layout.Id);
            writer.WriteString("name", layout.Name);

            writer.WriteStartArray("columnDividers");
            foreach (var d in layout.ColumnDividers) writer.WriteNumberValue(d);
            writer.WriteEndArray();

            writer.WriteStartArray("rowDividers");
            foreach (var d in layout.RowDividers) writer.WriteNumberValue(d);
            writer.WriteEndArray();

            writer.WriteNumber("outerMargin", layout.OuterMargin);
            writer.WriteNumber("cellGap", layout.CellGap);
            writer.WriteNumber("minTrackFraction", layout.MinTrackFraction);
            if (layout.MosaicRoot is not null)
            {
                writer.WritePropertyName("mosaicRoot");
                splitConverter.Write(writer, layout.MosaicRoot, opts);
            }
            writer.WriteBoolean("isDefault", layout.IsDefault);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteSettings(Utf8JsonWriter writer, AppSettings s)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("isPaused", s.IsPaused);
        writer.WriteBoolean("enableDragToSnap", s.EnableDragToSnap);
        writer.WriteString("dragTrigger", s.DragTrigger.ToJsonString());
        writer.WriteString("sweepModifier", s.SweepModifier.ToJsonString());
        writer.WriteNumber("dividerSpanThreshold", s.DividerSpanThreshold);
        writer.WriteBoolean("enableDividerAutoSpan", s.EnableDividerAutoSpan);
        writer.WriteBoolean("enableLinkedWindowResizing", s.EnableLinkedWindowResizing);
        writer.WriteBoolean("lockGridLayout", s.LockGridLayout);
        writer.WriteBoolean("restoreSizeOnUnsnap", s.RestoreSizeOnUnsnap);
        writer.WriteBoolean("enableEdgeSnapping", s.EnableEdgeSnapping);
        writer.WriteNumber("dragActivationDelayMs", AppSettings.SanitizeDragActivationDelayMs(s.DragActivationDelayMs));
        writer.WriteBoolean("showVisualFeedback", s.ShowVisualFeedback);
        writer.WriteNumber("overlayOpacity", AppSettings.SanitizeOverlayOpacity(s.OverlayOpacity));
        writer.WriteBoolean("autoRealignOnDisplayChange", s.AutoRealignOnDisplayChange);
        writer.WriteBoolean("automaticTiling", s.AutomaticTiling);
        writer.WriteBoolean("checkForUpdatesAutomatically", s.CheckForUpdatesAutomatically);
        writer.WriteBoolean("followWindowToDesktop", s.FollowWindowToDesktop);
        writer.WriteBoolean("realignWindowOnDesktopMove", s.RealignWindowOnDesktopMove);
        writer.WriteBoolean("showWorkspaceNameInMenuBar", s.ShowWorkspaceNameInMenuBar);
        writer.WriteBoolean("launchAtLogin", s.LaunchAtLogin);

        writer.WriteStartArray("excludedAppIdentifiers");
        foreach (var app in s.ExcludedAppIdentifiers) writer.WriteStringValue(app);
        writer.WriteEndArray();

        writer.WriteStartObject("shortcuts");
        foreach (var (action, binding) in s.Shortcuts)
        {
            writer.WritePropertyName(ShortcutCatalog.Metadata[action].JsonKey);
            WriteShortcutBinding(writer, binding);
        }
        writer.WriteEndObject();

        writer.WriteStartArray("clearedShortcutActions");
        foreach (var action in s.ClearedShortcutActions)
        {
            writer.WriteStringValue(ShortcutCatalog.Metadata[action].JsonKey);
        }
        writer.WriteEndArray();

        writer.WriteEndObject();
    }

    private static void WriteShortcutBinding(Utf8JsonWriter writer, ShortcutBinding binding)
    {
        writer.WriteStartObject();
        writer.WriteString("key", binding.Key);
        writer.WriteStartObject("modifiers");
        writer.WriteBoolean("control", binding.Modifiers.Control);
        writer.WriteBoolean("alt", binding.Modifiers.Alt);
        writer.WriteBoolean("shift", binding.Modifiers.Shift);
        writer.WriteBoolean("win", binding.Modifiers.Win);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static List<GridLayout>? DecodeLayoutArray(JsonElement arr)
    {
        if (arr.ValueKind != JsonValueKind.Array) return null;
        var list = new List<GridLayout>();
        foreach (var item in arr.EnumerateArray())
        {
            var layout = DecodeLayout(item);
            if (layout is null) return null;
            list.Add(layout);
        }
        return list;
    }

    private static GridLayout? DecodeLayout(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        if (!el.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) return null;
        if (!el.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String) return null;

        var id = idEl.GetString()!;
        var name = nameEl.GetString()!;
        var cols = el.TryGetProperty("columnDividers", out var colEl) ? DecodeDoubleArray(colEl) : [];
        var rows = el.TryGetProperty("rowDividers", out var rowEl) ? DecodeDoubleArray(rowEl) : [];
        var outerMargin = el.TryGetProperty("outerMargin", out var om) && om.ValueKind == JsonValueKind.Number ? om.GetDouble() : 8;
        var cellGap = el.TryGetProperty("cellGap", out var cg) && cg.ValueKind == JsonValueKind.Number ? cg.GetDouble() : 8;
        var minTrack = el.TryGetProperty("minTrackFraction", out var mt) && mt.ValueKind == JsonValueKind.Number ? mt.GetDouble() : GridLayout.DefaultMinTrackFraction;

        SplitNode? mosaicRoot = null;
        if (el.TryGetProperty("mosaicRoot", out var mr) && mr.ValueKind != JsonValueKind.Null)
        {
            if (mr.ValueKind != JsonValueKind.Object) return null;
            try
            {
                mosaicRoot = SplitNodeJsonConverter.DecodeElement(mr);
            }
            catch
            {
                return null;
            }
        }

        var isDefault = el.TryGetProperty("isDefault", out var isDefEl) &&
                        (isDefEl.ValueKind == JsonValueKind.True || isDefEl.ValueKind == JsonValueKind.False)
            ? isDefEl.GetBoolean()
            : GridLayout.StarterPresetNames.Contains(name);

        return new GridLayout(id, name, cols, rows, outerMargin, cellGap, minTrack, mosaicRoot, isDefault);
    }

    private static double[] DecodeDoubleArray(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Array) return [];
        var result = new List<double>();
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number) result.Add(item.GetDouble());
        }
        return result.ToArray();
    }

    private static Dictionary<string, string> DecodeStringMap(JsonElement el)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (el.ValueKind != JsonValueKind.Object) return map;
        foreach (var prop in el.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                map[prop.Name] = prop.Value.GetString()!;
            }
        }
        return map;
    }

    private static ShortcutBinding? DecodeShortcutBinding(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        if (!el.TryGetProperty("key", out var kEl) || kEl.ValueKind != JsonValueKind.String) return null;
        if (!el.TryGetProperty("modifiers", out var mEl) || mEl.ValueKind != JsonValueKind.Object) return null;

        var key = kEl.GetString()?.Trim();
        if (string.IsNullOrEmpty(key)) return null;

        bool Mod(params string[] names)
        {
            foreach (var n in names)
            {
                if (mEl.TryGetProperty(n, out var mv) && mv.ValueKind == JsonValueKind.True) return true;
            }
            return false;
        }

        var mods = new ShortcutModifiers(
            Control: Mod("control", "ctrl"),
            Alt: Mod("alt", "option"),
            Shift: Mod("shift"),
            Win: Mod("win", "super", "command", "meta"));
        return mods.HasAny ? new ShortcutBinding(key, mods) : null;
    }

    private static Dictionary<string, ShortcutBinding> DecodeShortcutMap(JsonElement el)
    {
        var map = new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        if (el.ValueKind != JsonValueKind.Object) return map;
        foreach (var prop in el.EnumerateObject())
        {
            var binding = DecodeShortcutBinding(prop.Value);
            if (!string.IsNullOrEmpty(prop.Name) && binding is not null)
            {
                map[prop.Name] = binding;
            }
        }
        return map;
    }

    private static List<LogicalWorkspace> DecodeLogicalWorkspaceArray(JsonElement el)
    {
        var list = new List<LogicalWorkspace>();
        if (el.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!item.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String) continue;

            var id = item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                ? idEl.GetString()
                : null;
            var symbol = item.TryGetProperty("symbolName", out var symEl) && symEl.ValueKind == JsonValueKind.String
                ? symEl.GetString()
                : "briefcase.fill";
            var layoutId = item.TryGetProperty("layoutID", out var lidEl) && lidEl.ValueKind == JsonValueKind.String
                ? lidEl.GetString()
                : null;

            var assigned = new List<string>();
            if ((item.TryGetProperty("assignedAppIdentifiers", out var appsEl) ||
                 item.TryGetProperty("assignedBundleIdentifiers", out appsEl)) &&
                appsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in appsEl.EnumerateArray())
                {
                    if (a.ValueKind == JsonValueKind.String)
                    {
                        var val = a.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(val)) assigned.Add(val);
                    }
                }
            }

            var hideOtherApps = item.TryGetProperty("hideOtherApps", out var hoEl) &&
                                (hoEl.ValueKind == JsonValueKind.True || hoEl.ValueKind == JsonValueKind.False)
                ? hoEl.GetBoolean()
                : true;
            var shortcut = item.TryGetProperty("shortcut", out var scEl) && scEl.ValueKind == JsonValueKind.Object
                ? DecodeShortcutBinding(scEl)
                : null;
            var moveShortcut = item.TryGetProperty("moveWindowShortcut", out var mscEl) && mscEl.ValueKind == JsonValueKind.Object
                ? DecodeShortcutBinding(mscEl)
                : null;

            list.Add(LogicalWorkspace.Create(
                name: nameEl.GetString()!,
                id: id,
                symbolName: symbol,
                layoutId: layoutId,
                assignedAppIdentifiers: assigned,
                hideOtherApps: hideOtherApps,
                shortcut: shortcut,
                moveWindowShortcut: moveShortcut));
        }
        return list;
    }

    private static List<WindowRule> DecodeWindowRuleArray(JsonElement el)
    {
        var list = new List<WindowRule>();
        if (el.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            string? appId = null;
            if (item.TryGetProperty("appIdentifier", out var aidEl) && aidEl.ValueKind == JsonValueKind.String)
                appId = aidEl.GetString();
            else if (item.TryGetProperty("bundleIdentifier", out var bidEl) && bidEl.ValueKind == JsonValueKind.String)
                appId = bidEl.GetString();
            if (string.IsNullOrWhiteSpace(appId)) continue;

            var id = item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() : null;
            var title = item.TryGetProperty("windowTitleContains", out var tEl) && tEl.ValueKind == JsonValueKind.String ? tEl.GetString() : null;
            var tileIndex = item.TryGetProperty("tileIndex", out var tiEl) && tiEl.ValueKind == JsonValueKind.Number && tiEl.TryGetInt32(out var ti) ? ti : 1;
            var layoutId = item.TryGetProperty("layoutID", out var lidEl) && lidEl.ValueKind == JsonValueKind.String ? lidEl.GetString() : null;
            var displayId = item.TryGetProperty("displayID", out var didEl) && didEl.ValueKind == JsonValueKind.String ? didEl.GetString() : null;
            var isEnabled = item.TryGetProperty("isEnabled", out var enEl) && (enEl.ValueKind == JsonValueKind.True || enEl.ValueKind == JsonValueKind.False)
                ? enEl.GetBoolean()
                : true;

            list.Add(WindowRule.Create(appId, id, title, tileIndex, layoutId, displayId, isEnabled));
        }
        return list;
    }

    private static AppSettings DecodeSettings(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return AppSettings.CreateDefault();

        bool BoolProp(string name, bool fallback) =>
            el.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
                ? v.GetBoolean()
                : fallback;

        var excluded = new List<string>();
        if ((el.TryGetProperty("excludedAppIdentifiers", out var exEl) ||
             el.TryGetProperty("excludedBundleIdentifiers", out exEl)) &&
            exEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in exEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var s = item.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(s)) excluded.Add(s);
                }
            }
        }

        var shortcuts = ShortcutCatalog.DefaultWindowsShortcuts();
        if (el.TryGetProperty("shortcuts", out var scEl) && scEl.ValueKind == JsonValueKind.Object)
        {
            var parsed = new Dictionary<ShortcutAction, ShortcutBinding>();
            var anyProp = false;
            foreach (var prop in scEl.EnumerateObject())
            {
                anyProp = true;
                if (!ShortcutCatalog.TryParseJsonKey(prop.Name, out var action)) continue;
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                if (!prop.Value.TryGetProperty("key", out var kEl) || kEl.ValueKind != JsonValueKind.String) continue;
                if (!prop.Value.TryGetProperty("modifiers", out var mEl) || mEl.ValueKind != JsonValueKind.Object) continue;

                bool Mod(params string[] names)
                {
                    foreach (var n in names)
                    {
                        if (mEl.TryGetProperty(n, out var mv) && mv.ValueKind == JsonValueKind.True) return true;
                    }
                    return false;
                }

                parsed[action] = new ShortcutBinding(
                    kEl.GetString()!,
                    new ShortcutModifiers(
                        Control: Mod("control", "ctrl"),
                        Alt: Mod("alt", "option"),
                        Shift: Mod("shift"),
                        Win: Mod("win", "super", "command", "meta")));
            }
            if (!anyProp || parsed.Count > 0)
            {
                shortcuts = parsed;
            }
        }

        var cleared = new HashSet<ShortcutAction>();
        if (el.TryGetProperty("clearedShortcutActions", out var clEl) && clEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in clEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String &&
                    ShortcutCatalog.TryParseJsonKey(item.GetString() ?? "", out var act))
                {
                    cleared.Add(act);
                }
            }
        }

        return new AppSettings
        {
            IsPaused = BoolProp("isPaused", false),
            EnableDragToSnap = BoolProp("enableDragToSnap", true),
            DragTrigger = el.TryGetProperty("dragTrigger", out var dt) && dt.ValueKind == JsonValueKind.String
                ? ModifierLabels.ParseDragTrigger(dt.GetString())
                : DragTriggerModifier.Shift,
            SweepModifier = el.TryGetProperty("sweepModifier", out var sm) && sm.ValueKind == JsonValueKind.String
                ? ModifierLabels.ParseSweepModifier(sm.GetString())
                : SweepModifier.Automatic,
            DividerSpanThreshold = el.TryGetProperty("dividerSpanThreshold", out var th) && th.ValueKind == JsonValueKind.Number && double.IsFinite(th.GetDouble())
                ? Math.Max(0, th.GetDouble())
                : 24,
            EnableDividerAutoSpan = BoolProp("enableDividerAutoSpan", true),
            EnableLinkedWindowResizing = BoolProp("enableLinkedWindowResizing", true),
            LockGridLayout = BoolProp("lockGridLayout", false),
            RestoreSizeOnUnsnap = BoolProp("restoreSizeOnUnsnap", true),
            EnableEdgeSnapping = BoolProp("enableEdgeSnapping", false),
            DragActivationDelayMs = el.TryGetProperty("dragActivationDelayMs", out var dm) && dm.ValueKind == JsonValueKind.Number && dm.TryGetInt32(out var rawDelay)
                ? AppSettings.SanitizeDragActivationDelayMs(rawDelay)
                : 0,
            ShowVisualFeedback = BoolProp("showVisualFeedback", true),
            OverlayOpacity = el.TryGetProperty("overlayOpacity", out var oo) && oo.ValueKind == JsonValueKind.Number
                ? AppSettings.SanitizeOverlayOpacity(oo.GetDouble())
                : 1.0,
            AutoRealignOnDisplayChange = BoolProp("autoRealignOnDisplayChange", true),
            AutomaticTiling = BoolProp("automaticTiling", false),
            CheckForUpdatesAutomatically = BoolProp("checkForUpdatesAutomatically", false),
            FollowWindowToDesktop = BoolProp("followWindowToDesktop", true),
            RealignWindowOnDesktopMove = BoolProp("realignWindowOnDesktopMove", true),
            ShowWorkspaceNameInMenuBar = BoolProp("showWorkspaceNameInMenuBar", false),
            LaunchAtLogin = BoolProp("launchAtLogin", false),
            ExcludedAppIdentifiers = excluded,
            Shortcuts = shortcuts,
            ClearedShortcutActions = cleared,
        };
    }
}

/// <summary>Atomic file-backed persistence store (%APPDATA%\TesserGrid\state.json on Windows).</summary>
public sealed class FilePresetStore
{
    public string FilePath { get; }

    public FilePresetStore(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            FilePath = customPath;
        }
        else
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
            {
                appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            }
            FilePath = Path.Combine(appData, "TesserGrid", "state.json");
        }
    }

    public WorkspaceState Load()
    {
        if (!File.Exists(FilePath))
        {
            var fresh = WorkspaceState.InitialDefault();
            Save(fresh);
            return fresh;
        }

        var info = new FileInfo(FilePath);
        if (info.Length > WorkspaceState.MaxStateFileBytes)
        {
            throw new PresetStoreException(
                PresetStoreErrorCode.FileTooLarge,
                $"State file size ({info.Length} bytes) exceeds safety limit.");
        }

        var text = File.ReadAllText(FilePath, Encoding.UTF8);
        return PresetSerializer.ParseWorkspaceStateJson(text);
    }

    public void Save(WorkspaceState state)
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = PresetSerializer.SerializeWorkspaceStateJson(state);
        var tmpPath = $"{FilePath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmpPath, json, Encoding.UTF8);
        File.Move(tmpPath, FilePath, overwrite: true);
    }

    public string? BackupCorruptFile(long? timestampSeconds = null)
    {
        if (!File.Exists(FilePath)) return null;
        var stamp = timestampSeconds ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var dir = Path.GetDirectoryName(FilePath) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(FilePath);
        var ext = Path.GetExtension(FilePath);
        var backupPath = Path.Combine(dir, $"{stem}.corrupt-{stamp}{ext}");
        File.Copy(FilePath, backupPath, overwrite: true);
        return backupPath;
    }
}
