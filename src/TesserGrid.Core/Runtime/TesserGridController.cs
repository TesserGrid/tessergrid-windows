using TesserGrid.Core.Geometry;
using TesserGrid.Core.Localization;
using TesserGrid.Core.Models;
using TesserGrid.Core.Persistence;

namespace TesserGrid.Core.Runtime;

public sealed record DisplayInfo(
    string Id,
    string Name,
    bool IsPrimary,
    GridRect Frame,
    GridRect WorkArea,
    double DpiScale = 1.0);

public sealed record WorkspaceInfo(
    string Id,
    int Index,
    string Name,
    bool IsCurrent);

public sealed record ManagedWindowInfo(
    string Id,
    string AppId,
    string Title,
    GridRect Frame,
    bool IsMovable = true,
    bool IsResizable = true);

public readonly record struct ModifierState(
    bool Shift = false,
    bool Control = false,
    bool Alt = false,
    bool Win = false);

public sealed record OverlayState(
    DisplayInfo Display,
    GridLayout Layout,
    SnapTarget? HighlightedTarget,
    bool IsSweepSpanning,
    DragTriggerModifier TriggerModifier,
    string SweepModifierLabel,
    string? WorkspaceName,
    bool IsGridLocked,
    double OverlayOpacity = 1.0);

public sealed record QuickSnapOverlayState(
    DisplayInfo Display,
    GridLayout Layout,
    SnapTarget? HighlightedTarget,
    string? WorkspaceName,
    string? WindowAppName,
    double OverlayOpacity = 1.0);

public enum FocusNeighborResult
{
    Focused,
    NoNeighbor,
    Failed,
}

public sealed record AutomaticMembership(string? SpaceId, IReadOnlySet<string> WindowIds)
{
    public bool ShouldTile(AutomaticMembership? previous)
    {
        if (previous is null || !string.Equals(previous.SpaceId, SpaceId, StringComparison.Ordinal))
        {
            return false;
        }
        return WindowIds.Count > 0 && !WindowIds.SetEquals(previous.WindowIds);
    }
}

public interface IPlatformAdapter
{
    IReadOnlyList<DisplayInfo> GetDisplays();
    WorkspaceInfo? GetActiveWorkspace(string? displayId = null);
    IReadOnlyList<WorkspaceInfo> GetWorkspaces(string? displayId = null);
    ManagedWindowInfo? GetFocusedWindow();
    IReadOnlyList<ManagedWindowInfo> GetVisibleWindows(string displayId) => [];
    IReadOnlyList<ManagedWindowInfo> GetAutomaticTilingCandidates() =>
        GetDisplays().SelectMany(d => GetVisibleWindows(d.Id)).ToList();
    GridRect? GetWindowFrame(string windowId);
    bool SetWindowFrame(string windowId, GridRect frame, GridRect? constrainBounds = null);
    Task<bool> FocusWindowAsync(string windowId, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
    void PersistState(WorkspaceState state);
    void ShowDragOverlay(OverlayState overlay);
    void HideOverlay();
    void ShowQuickSnapOverlay(QuickSnapOverlayState overlay) { }
    void HideQuickSnapOverlay() { }
    void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target);
    void FlashToast(DisplayInfo display, string title, string subtitle);
    void ToggleGridEditor(DisplayInfo display, string? spaceId);
    bool SwitchToWorkspace(string spaceId) => false;
    bool MoveWindowToWorkspace(string windowId, string spaceId, bool follow) => false;
    void ApplyWorkspaceAppVisibility(
        IReadOnlySet<string> assignedAppIds,
        bool hideOtherApps,
        IReadOnlySet<string> excludedAppIds) { }
}

public static class DisplayHelpers
{
    public static List<DisplayInfo> OrderedDisplays(IReadOnlyList<DisplayInfo> displays) =>
        displays
            .OrderBy(d => Math.Round(d.Frame.X))
            .ThenBy(d => Math.Round(d.Frame.Y))
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .ToList();

    public static DisplayInfo? PrimaryDisplay(IReadOnlyList<DisplayInfo> displays) =>
        displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault();

    public static string DisambiguatedDisplayName(DisplayInfo display, IReadOnlyList<DisplayInfo> displays)
    {
        var matching = displays.Where(d => string.Equals(d.Name, display.Name, StringComparison.Ordinal)).ToList();
        if (matching.Count <= 1) return display.Name;
        var idx = matching.FindIndex(d => string.Equals(d.Id, display.Id, StringComparison.Ordinal));
        return idx >= 0 ? $"{display.Name} ({idx + 1})" : display.Name;
    }

    public static DisplayInfo? AdjacentDisplay(IReadOnlyList<DisplayInfo> displays, DisplayInfo current, int step)
    {
        var sorted = OrderedDisplays(displays);
        if (sorted.Count <= 1) return null;
        var idx = sorted.FindIndex(d => string.Equals(d.Id, current.Id, StringComparison.Ordinal));
        if (idx < 0) return null;
        var nextIdx = ((idx + step) % sorted.Count + sorted.Count) % sorted.Count;
        return sorted[nextIdx];
    }

    public static DisplayInfo? DisplayContainingPoint(IReadOnlyList<DisplayInfo> displays, GridPoint point) =>
        displays.FirstOrDefault(d => d.Frame.Contains(point));

    public static DisplayInfo? DisplayForWindowFrame(IReadOnlyList<DisplayInfo> displays, GridRect frame)
    {
        var std = frame.Standardized();
        DisplayInfo? best = null;
        var bestArea = 0.0;
        foreach (var d in displays)
        {
            var inter = d.Frame.Intersect(std);
            if (inter.HasValue && inter.Value.Area > bestArea)
            {
                bestArea = inter.Value.Area;
                best = d;
            }
        }
        if (best is not null) return best;
        return DisplayContainingPoint(displays, new GridPoint(std.MidX, std.MidY)) ?? PrimaryDisplay(displays);
    }

    public static bool IsTriggerActive(DragTriggerModifier trigger, ModifierState mods) => trigger switch
    {
        DragTriggerModifier.None => true,
        DragTriggerModifier.Shift => mods.Shift,
        DragTriggerModifier.Win => mods.Win,
        DragTriggerModifier.Alt => mods.Alt,
        DragTriggerModifier.Control => mods.Control,
        _ => false,
    };

    public static bool IsModifierPressed(DragTriggerModifier mod, ModifierState mods) => mod switch
    {
        DragTriggerModifier.Shift => mods.Shift,
        DragTriggerModifier.Win => mods.Win,
        DragTriggerModifier.Alt => mods.Alt,
        DragTriggerModifier.Control => mods.Control,
        _ => false,
    };
}

public sealed class TesserGridController
{
    private const int MaxSnappedWindowEntries = 256;
    private const int MaxRuleAppliedWindowIds = 512;

    private sealed record SnappedWindowEntry(
        string WindowId,
        string AppId,
        string DisplayId,
        string? SpaceId,
        SnapTarget Target,
        double? OriginalWidth = null,
        double? OriginalHeight = null);

    private sealed class MoveDragSession
    {
        public required ManagedWindowInfo Window { get; init; }
        public required GridRect InitialFrame { get; init; }
        public long StartedAtMs { get; init; }
        public bool IsOverlayShowing { get; set; }
        public bool IsCancelled { get; set; }
        public bool IsEdgeOverlayTriggered { get; set; }
        public GridDirection? EdgeSnapDirection { get; set; }
        public DisplayInfo? ActiveDisplay { get; set; }
        public SnapTarget? ActiveTarget { get; set; }
        public SnapTarget? SweepAnchorTarget { get; set; }
    }

    private sealed record QuickSnapContext(
        ManagedWindowInfo Window,
        DisplayInfo Display,
        string? SpaceId,
        GridLayout Layout);

    private sealed class ResizeDragSession
    {
        public required ManagedWindowInfo Window { get; init; }
        public required GridRect InitialFrame { get; init; }
        public required DisplayInfo Display { get; init; }
        public required string? SpaceId { get; init; }
        public required GridLayout BaseLayout { get; init; }
        public required GridLayout LatestLayout { get; set; }
        public required SnapTarget WindowTarget { get; init; }
        public required List<SnappedWindowEntry> Neighbors { get; init; }
        public int? MovedColumnDivider { get; set; }
        public int? MovedRowDivider { get; set; }
        public HashSet<string> MovedSplitIds { get; } = new(StringComparer.Ordinal);
    }

    private WorkspaceState _state;
    private readonly IPlatformAdapter _adapter;
    private readonly WindowFrameHistory<string> _frameHistory = new(20, 200);
    private readonly Dictionary<string, SnappedWindowEntry> _snappedWindows = new(StringComparer.Ordinal);
    private readonly Queue<string> _snappedWindowOrder = new();
    private readonly HashSet<string> _ruleAppliedWindowIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _ruleAppliedOrder = new();
    private readonly Dictionary<string, AutomaticMembership> _automaticMembership = new(StringComparer.Ordinal);
    private readonly object _focusQueueLock = new();
    private Task _focusTailTask = Task.CompletedTask;
    private CancellationTokenSource _focusCts = new();
    private Guid _focusSession = Guid.NewGuid();
    private MoveDragSession? _moveDrag;
    private ResizeDragSession? _resizeDrag;
    private QuickSnapContext? _quickSnapContext;

    public TesserGridController(WorkspaceState initialState, IPlatformAdapter adapter)
    {
        _state = initialState;
        _adapter = adapter;
    }

    public WorkspaceState State => _state;
    public bool IsPaused => _state.Settings.IsPaused;
    public bool AutomaticTiling => _state.Settings.AutomaticTiling;
    public IReadOnlyList<WindowRule> WindowRules => _state.WindowRules;
    public bool IsQuickSnapOverlayOpen => _quickSnapContext is not null;
    public List<GridLayout> DefaultLayouts => GridLayout.GetDefaultLayouts(_state.Layouts);
    public List<GridLayout> CustomLayouts => GridLayout.GetCustomLayouts(_state.Layouts);
    public IReadOnlyList<LogicalWorkspace> LogicalWorkspaces => _state.LogicalWorkspaces;
    public LogicalWorkspace? ActiveLogicalWorkspace =>
        string.IsNullOrWhiteSpace(_state.ActiveLogicalWorkspaceId)
            ? null
            : _state.LogicalWorkspaces.FirstOrDefault(w => string.Equals(w.Id, _state.ActiveLogicalWorkspaceId, StringComparison.Ordinal));
    public bool IsGridEditorOpen { get; private set; }
    public bool IsMoveDragActive => _moveDrag is not null && !_moveDrag.IsCancelled;
    public bool IsResizeDragActive => _resizeDrag is not null;

    public string DisplayNameForWorkspace(WorkspaceInfo workspace) =>
        _state.CustomNameForSpace(workspace.Id) ?? workspace.Name;

    public string? ActiveWorkspaceDisplayName(string? displayId = null)
    {
        var logical = ActiveLogicalWorkspace;
        if (logical is not null) return logical.DisplayName;
        var resolvedDisplayId = displayId ?? ResolveActiveDisplay()?.Id;
        var ws = _adapter.GetActiveWorkspace(resolvedDisplayId);
        return ws is not null ? DisplayNameForWorkspace(ws) : null;
    }

    public string? MenuBarWorkspaceLabel()
    {
        var logical = ActiveLogicalWorkspace;
        if (logical is not null) return logical.DisplayName;

        var ordered = DisplayHelpers.OrderedDisplays(_adapter.GetDisplays());
        if (ordered.Count == 0) return ActiveWorkspaceDisplayName();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var labels = new List<string>();
        foreach (var display in ordered)
        {
            var ws = _adapter.GetActiveWorkspace(display.Id);
            if (ws is null || !seen.Add(ws.Id)) continue;
            labels.Add(DisplayNameForWorkspace(ws));
        }
        return labels.Count > 0 ? string.Join(" · ", labels) : ActiveWorkspaceDisplayName();
    }

    public bool SetCustomSpaceName(string spaceId, string? name)
    {
        var next = _state.SetCustomSpaceName(spaceId, name);
        if (ReferenceEquals(next, _state)) return false;
        _state = next;
        _adapter.PersistState(_state);
        return true;
    }

    public void SetSpaceShortcut(string spaceId, ShortcutBinding? binding)
    {
        var next = _state;
        if (binding is not null)
        {
            next = next.RemoveDuplicateShortcuts(binding, excludingSpaceId: spaceId);
        }
        next = next.SetSpaceShortcut(spaceId, binding);
        _state = next;
        _adapter.PersistState(_state);
    }

    public void SetSpaceMoveShortcut(string spaceId, ShortcutBinding? binding)
    {
        var next = _state;
        if (binding is not null)
        {
            next = next.RemoveDuplicateShortcuts(binding, excludingSpaceMoveId: spaceId);
        }
        next = next.SetSpaceMoveShortcut(spaceId, binding);
        _state = next;
        _adapter.PersistState(_state);
    }

    public void SetShortcut(ShortcutAction action, ShortcutBinding? binding)
    {
        var next = _state;
        if (binding is not null)
        {
            next = next.RemoveDuplicateShortcuts(binding, excludingAction: action);
        }
        var map = new Dictionary<ShortcutAction, ShortcutBinding>(next.Settings.Shortcuts);
        var cleared = new HashSet<ShortcutAction>(next.Settings.ClearedShortcutActions);
        if (binding is null)
        {
            map.Remove(action);
            cleared.Add(action);
        }
        else
        {
            map[action] = binding;
            cleared.Remove(action);
        }
        _state = next with { Settings = next.Settings with { Shortcuts = map, ClearedShortcutActions = cleared } };
        _adapter.PersistState(_state);
    }

    public LogicalWorkspace CreateLogicalWorkspace(
        string name,
        string? symbolName = null,
        string? layoutId = null,
        IEnumerable<string>? assignedAppIdentifiers = null,
        bool hideOtherApps = true,
        ShortcutBinding? shortcut = null,
        ShortcutBinding? moveWindowShortcut = null)
    {
        var workspace = LogicalWorkspace.Create(
            name: name,
            symbolName: symbolName,
            layoutId: layoutId,
            assignedAppIdentifiers: assignedAppIdentifiers,
            hideOtherApps: hideOtherApps,
            shortcut: shortcut,
            moveWindowShortcut: moveWindowShortcut);
        var next = _state;
        if (workspace.Shortcut is not null)
        {
            next = next.RemoveDuplicateShortcuts(workspace.Shortcut, excludingWorkspaceId: workspace.Id);
        }
        if (workspace.MoveWindowShortcut is not null)
        {
            next = next.RemoveDuplicateShortcuts(workspace.MoveWindowShortcut, excludingWorkspaceMoveId: workspace.Id);
        }
        next = next.UpsertLogicalWorkspace(workspace);
        _state = next;
        _adapter.PersistState(_state);
        return _state.LogicalWorkspaces.FirstOrDefault(w => string.Equals(w.Id, workspace.Id, StringComparison.Ordinal)) ?? workspace;
    }

    public void UpdateLogicalWorkspace(LogicalWorkspace workspace)
    {
        var next = _state;
        if (workspace.Shortcut is not null)
        {
            next = next.RemoveDuplicateShortcuts(workspace.Shortcut, excludingWorkspaceId: workspace.Id);
        }
        if (workspace.MoveWindowShortcut is not null)
        {
            next = next.RemoveDuplicateShortcuts(workspace.MoveWindowShortcut, excludingWorkspaceMoveId: workspace.Id);
        }
        next = next.UpsertLogicalWorkspace(workspace);
        _state = next;
        _adapter.PersistState(_state);
    }

    public void SetLogicalWorkspaceShortcut(string workspaceId, ShortcutBinding? binding)
    {
        var existing = _state.LogicalWorkspaces.FirstOrDefault(w => string.Equals(w.Id, workspaceId, StringComparison.Ordinal));
        if (existing is null) return;
        var next = _state;
        if (binding is not null)
        {
            next = next.RemoveDuplicateShortcuts(binding, excludingWorkspaceId: workspaceId);
        }
        next = next.UpsertLogicalWorkspace(existing with { Shortcut = binding });
        _state = next;
        _adapter.PersistState(_state);
    }

    public void SetLogicalWorkspaceMoveShortcut(string workspaceId, ShortcutBinding? binding)
    {
        var existing = _state.LogicalWorkspaces.FirstOrDefault(w => string.Equals(w.Id, workspaceId, StringComparison.Ordinal));
        if (existing is null) return;
        var next = _state;
        if (binding is not null)
        {
            next = next.RemoveDuplicateShortcuts(binding, excludingWorkspaceMoveId: workspaceId);
        }
        next = next.UpsertLogicalWorkspace(existing with { MoveWindowShortcut = binding });
        _state = next;
        _adapter.PersistState(_state);
    }

    // Per-App Auto-Snap Rules
    public WindowRule CreateWindowRule(
        string appIdentifier,
        string? windowTitleContains = null,
        int tileIndex = 1,
        string? layoutId = null,
        string? displayId = null,
        bool isEnabled = true)
    {
        var rule = WindowRule.Create(appIdentifier, null, windowTitleContains, tileIndex, layoutId, displayId, isEnabled);
        _state = _state.UpsertWindowRule(rule);
        _adapter.PersistState(_state);
        return _state.WindowRules.FirstOrDefault(r => string.Equals(r.Id, rule.Id, StringComparison.Ordinal)) ?? rule;
    }

    public void UpdateWindowRule(WindowRule rule)
    {
        _state = _state.UpsertWindowRule(rule);
        _adapter.PersistState(_state);
    }

    public bool DeleteWindowRule(string ruleId)
    {
        var next = _state.DeleteWindowRule(ruleId);
        if (next is null) return false;
        _state = next;
        _adapter.PersistState(_state);
        return true;
    }

    public bool ApplyMatchingRuleToWindow(ManagedWindowInfo window)
    {
        if (_state.Settings.IsPaused || IsAppExcluded(window.AppId) || !window.IsResizable) return false;
        if (_ruleAppliedWindowIds.Contains(window.Id)) return false;

        var rule = _state.MatchingWindowRule(window.AppId, window.Title);
        if (rule is null) return false;

        var displays = _adapter.GetDisplays();
        var frame = _adapter.GetWindowFrame(window.Id) ?? window.Frame;
        var targetDisplay = (!string.IsNullOrEmpty(rule.DisplayId)
                ? displays.FirstOrDefault(d => string.Equals(d.Id, rule.DisplayId, StringComparison.Ordinal))
                : null)
            ?? DisplayHelpers.DisplayForWindowFrame(displays, frame)
            ?? DisplayHelpers.PrimaryDisplay(displays);
        if (targetDisplay is null) return false;

        var spaceId = _adapter.GetActiveWorkspace(targetDisplay.Id)?.Id;
        var layout = (!string.IsNullOrEmpty(rule.LayoutId)
                ? _state.Layouts.FirstOrDefault(l => string.Equals(l.Id, rule.LayoutId, StringComparison.Ordinal))
                : null)
            ?? _state.ResolveLayoutForWorkspace(targetDisplay.Id, spaceId);

        var target = FrameCalculator.TileTarget(rule.TileIndex, layout, targetDisplay.WorkArea)
                     ?? FrameCalculator.TileTarget(1, layout, targetDisplay.WorkArea);
        if (target is null) return false;

        RecordRuleAppliedWindow(window.Id);
        return SnapWindow(window, target, layout, targetDisplay, spaceId);
    }

    public bool DeleteLogicalWorkspace(string workspaceId)
    {
        var next = _state.DeleteLogicalWorkspace(workspaceId);
        if (next is null) return false;
        _state = next;
        _adapter.PersistState(_state);
        return true;
    }

    public void ClearActiveLogicalWorkspace()
    {
        var next = _state.SetActiveLogicalWorkspace(null);
        if (ReferenceEquals(next, _state)) return;
        _state = next;
        _adapter.PersistState(_state);
    }

    public bool ActivateLogicalWorkspace(string workspaceId, bool showFeedback = true)
    {
        var workspace = _state.LogicalWorkspaces.FirstOrDefault(w => string.Equals(w.Id, workspaceId, StringComparison.Ordinal));
        if (workspace is null) return false;

        var targetDisplay = ResolveActiveDisplay();
        _state = _state.SetActiveLogicalWorkspace(workspace.Id);

        GridLayout? appliedLayout = null;
        if (!string.IsNullOrWhiteSpace(workspace.LayoutId))
        {
            var matched = _state.Layouts.FirstOrDefault(l => string.Equals(l.Id, workspace.LayoutId, StringComparison.Ordinal));
            if (matched is not null)
            {
                appliedLayout = matched;
                var spaceId = targetDisplay is not null ? _adapter.GetActiveWorkspace(targetDisplay.Id)?.Id : null;
                SelectLayout(matched.Id, targetDisplay?.Id, spaceId);
            }
            else
            {
                _adapter.PersistState(_state);
            }
        }
        else
        {
            _adapter.PersistState(_state);
        }

        if (workspace.AssignedAppIdentifiers.Count > 0)
        {
            var assigned = new HashSet<string>(
                workspace.AssignedAppIdentifiers.Select(s => s.Trim()).Where(s => s.Length > 0),
                StringComparer.OrdinalIgnoreCase);
            var excluded = new HashSet<string>(
                _state.Settings.ExcludedAppIdentifiers.Select(s => s.Trim()).Where(s => s.Length > 0),
                StringComparer.OrdinalIgnoreCase);
            _adapter.ApplyWorkspaceAppVisibility(assigned, workspace.HideOtherApps, excluded);
        }

        if (showFeedback && targetDisplay is not null)
        {
            var parts = new List<string>();
            if (appliedLayout is not null) parts.Add(appliedLayout.Name);
            if (workspace.AssignedAppIdentifiers.Count > 0)
            {
                parts.Add(workspace.AssignedAppIdentifiers.Count == 1
                    ? "1 app"
                    : $"{workspace.AssignedAppIdentifiers.Count} apps");
            }
            EmitToast(targetDisplay, workspace.DisplayName, string.Join(" • ", parts));
        }

        return true;
    }

    public bool SendFrontWindowAppToLogicalWorkspace(string workspaceId, bool showFeedback = true)
    {
        if (_state.Settings.IsPaused) return false;
        var focused = FocusedEligibleWindow();
        if (focused is null || string.IsNullOrWhiteSpace(focused.AppId)) return false;
        var targetWorkspace = _state.LogicalWorkspaces.FirstOrDefault(w => string.Equals(w.Id, workspaceId, StringComparison.Ordinal));
        if (targetWorkspace is null) return false;

        var appId = focused.AppId.Trim();
        var updatedTarget = LogicalWorkspace.Create(
            name: targetWorkspace.Name,
            id: targetWorkspace.Id,
            symbolName: targetWorkspace.SymbolName,
            layoutId: targetWorkspace.LayoutId,
            assignedAppIdentifiers: targetWorkspace.AssignedAppIdentifiers.Append(appId),
            hideOtherApps: targetWorkspace.HideOtherApps,
            shortcut: targetWorkspace.Shortcut,
            moveWindowShortcut: targetWorkspace.MoveWindowShortcut);
        var nextState = _state.UpsertLogicalWorkspace(updatedTarget);

        var activeId = nextState.ActiveLogicalWorkspaceId;
        if (!string.IsNullOrEmpty(activeId) && !string.Equals(activeId, workspaceId, StringComparison.Ordinal))
        {
            var activeWs = nextState.LogicalWorkspaces.FirstOrDefault(w => string.Equals(w.Id, activeId, StringComparison.Ordinal));
            if (activeWs is not null)
            {
                var filtered = activeWs.AssignedAppIdentifiers
                    .Where(id => !string.Equals(id, appId, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (filtered.Count != activeWs.AssignedAppIdentifiers.Count)
                {
                    nextState = nextState.UpsertLogicalWorkspace(activeWs with { AssignedAppIdentifiers = filtered });
                }
            }
        }

        _state = nextState;
        _adapter.PersistState(_state);

        if (_state.Settings.FollowWindowToDesktop)
        {
            ActivateLogicalWorkspace(workspaceId, showFeedback);
            return true;
        }

        if (!string.IsNullOrEmpty(activeId) && !string.Equals(activeId, workspaceId, StringComparison.Ordinal))
        {
            var activeWs = _state.LogicalWorkspaces.FirstOrDefault(w => string.Equals(w.Id, activeId, StringComparison.Ordinal));
            if (activeWs is not null && activeWs.AssignedAppIdentifiers.Count > 0 && activeWs.HideOtherApps)
            {
                var assigned = new HashSet<string>(
                    activeWs.AssignedAppIdentifiers.Select(s => s.Trim()).Where(s => s.Length > 0),
                    StringComparer.OrdinalIgnoreCase);
                var excluded = new HashSet<string>(
                    _state.Settings.ExcludedAppIdentifiers.Select(s => s.Trim()).Where(s => s.Length > 0),
                    StringComparer.OrdinalIgnoreCase);
                _adapter.ApplyWorkspaceAppVisibility(assigned, true, excluded);
            }
        }

        var display = ResolveActiveDisplay();
        if (showFeedback && display is not null)
        {
            var label = string.IsNullOrEmpty(focused.Title) ? appId : focused.Title;
            EmitToast(display, TesserGridStrings.T("Sent to Workspace"), $"{label} → {updatedTarget.DisplayName}");
        }
        return true;
    }

    public bool MoveFrontWindowToDesktop(string spaceId, bool showFeedback = true)
    {
        if (_state.Settings.IsPaused) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;

        var allWs = _adapter.GetWorkspaces(ctx.Value.Display.Id);
        var targetWs = allWs.FirstOrDefault(w => string.Equals(w.Id, spaceId, StringComparison.Ordinal));
        var targetTitle = targetWs is not null
            ? DisplayNameForWorkspace(targetWs)
            : (_state.CustomNameForSpace(spaceId) ?? "Desktop");

        if (string.Equals(ctx.Value.SpaceId, spaceId, StringComparison.Ordinal))
        {
            if (showFeedback) EmitToast(ctx.Value.Display, targetTitle, TesserGridStrings.T("Already on this Desktop"));
            return true;
        }

        var follow = _state.Settings.FollowWindowToDesktop;
        var moved = _adapter.MoveWindowToWorkspace(ctx.Value.Window.Id, spaceId, follow);
        if (!moved) return false;

        if (follow && _state.ActiveLogicalWorkspaceId is not null)
        {
            _state = _state.SetActiveLogicalWorkspace(null);
            _adapter.PersistState(_state);
        }

        if (_state.Settings.RealignWindowOnDesktopMove && ctx.Value.Window.IsResizable)
        {
            var destLayout = _state.ResolveLayoutForWorkspace(ctx.Value.Display.Id, spaceId);
            var sourceTarget = ResolveSnappedTarget(ctx.Value.Window.Id, ctx.Value.Frame, ctx.Value.Display, ctx.Value.SpaceId, ctx.Value.Layout)
                               ?? FrameCalculator.NearestTarget(ctx.Value.Frame, ctx.Value.Layout, ctx.Value.Display.WorkArea);
            var destTarget = ctx.Value.Layout.Kind == destLayout.Kind
                ? destLayout.ClampTarget(sourceTarget)
                : FrameCalculator.NearestTarget(ctx.Value.Frame, destLayout, ctx.Value.Display.WorkArea);
            SnapWindow(ctx.Value.Window, destTarget, destLayout, ctx.Value.Display, spaceId);
        }
        else if (_snappedWindows.TryGetValue(ctx.Value.Window.Id, out var existing))
        {
            RecordSnappedEntry(existing with { SpaceId = spaceId });
        }

        if (showFeedback) EmitToast(ctx.Value.Display, TesserGridStrings.T("Moved Window"), targetTitle);
        ResetAutomaticTilingMembership();
        return true;
    }

    public bool MoveFrontWindowToAdjacentDesktop(int step, bool showFeedback = true)
    {
        if (_state.Settings.IsPaused) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;
        var allWs = _adapter.GetWorkspaces(ctx.Value.Display.Id);
        if (allWs.Count <= 1) return false;

        var currentIdx = -1;
        for (var i = 0; i < allWs.Count; i++)
        {
            if (string.Equals(allWs[i].Id, ctx.Value.SpaceId, StringComparison.Ordinal) || allWs[i].IsCurrent)
            {
                currentIdx = i;
                break;
            }
        }
        if (currentIdx < 0) return false;
        var nextIdx = currentIdx + step;
        if (nextIdx < 0 || nextIdx >= allWs.Count) return false;
        return MoveFrontWindowToDesktop(allWs[nextIdx].Id, showFeedback);
    }

    public bool SwitchToDesktopWorkspace(string spaceId, bool showFeedback = true)
    {
        var targetDisplay = ResolveActiveDisplay();
        var activeWs = _adapter.GetActiveWorkspace(targetDisplay?.Id);
        var allWs = _adapter.GetWorkspaces(targetDisplay?.Id);
        var targetWs = allWs.FirstOrDefault(w => string.Equals(w.Id, spaceId, StringComparison.Ordinal))
                       ?? (string.Equals(activeWs?.Id, spaceId, StringComparison.Ordinal) ? activeWs : null);

        if (string.Equals(activeWs?.Id, spaceId, StringComparison.Ordinal))
        {
            if (_state.ActiveLogicalWorkspaceId is not null)
            {
                _state = _state.SetActiveLogicalWorkspace(null);
                _adapter.PersistState(_state);
            }
            if (showFeedback && targetDisplay is not null)
            {
                var title = targetWs is not null
                    ? DisplayNameForWorkspace(targetWs)
                    : (_state.CustomNameForSpace(spaceId) ?? "Desktop");
                EmitToast(targetDisplay, title, TesserGridStrings.T("Already active"));
            }
            return true;
        }

        var switched = _adapter.SwitchToWorkspace(spaceId);
        if (!switched) return false;

        if (_state.ActiveLogicalWorkspaceId is not null)
        {
            _state = _state.SetActiveLogicalWorkspace(null);
            _adapter.PersistState(_state);
        }

        if (showFeedback && targetDisplay is not null)
        {
            var title = targetWs is not null
                ? DisplayNameForWorkspace(targetWs)
                : (_state.CustomNameForSpace(spaceId) ?? "Desktop");
            var layout = _state.ResolveLayoutForWorkspace(targetDisplay.Id, spaceId);
            EmitToast(targetDisplay, title, layout.Name);
        }
        ResetAutomaticTilingMembership();
        return true;
    }

    public void SetGridEditorOpen(bool open)
    {
        var wasOpen = IsGridEditorOpen;
        IsGridEditorOpen = open;
        if (wasOpen && !open)
        {
            ResetAutomaticTilingMembership();
        }
    }

    public void ReplaceState(WorkspaceState nextState, bool persist = true)
    {
        var prev = _state;
        _state = nextState;

        if (!prev.Settings.IsPaused && nextState.Settings.IsPaused)
        {
            CancelAllFocusTasks();
            CancelDrag();
            DismissQuickSnapOverlay();
        }

        if (!ExcludedListsEqual(prev.Settings.ExcludedAppIdentifiers, nextState.Settings.ExcludedAppIdentifiers))
        {
            PruneExcludedSnappedWindows();
        }

        if (prev.Settings.AutomaticTiling != nextState.Settings.AutomaticTiling ||
            prev.Settings.IsPaused != nextState.Settings.IsPaused ||
            !ExcludedListsEqual(prev.Settings.ExcludedAppIdentifiers, nextState.Settings.ExcludedAppIdentifiers))
        {
            ResetAutomaticTilingMembership();
        }

        if (persist) _adapter.PersistState(_state);
    }

    public bool IsAppExcluded(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return false;
        var norm = appId.Trim();
        return _state.Settings.ExcludedAppIdentifiers.Any(
            id => string.Equals(id.Trim(), norm, StringComparison.OrdinalIgnoreCase));
    }

    public void OnWindowClosed(string windowId)
    {
        _snappedWindows.Remove(windowId);
        _ruleAppliedWindowIds.Remove(windowId);
        _frameHistory.Clear(windowId);
        if (_moveDrag?.Window.Id == windowId) CancelDrag();
        if (_resizeDrag?.Window.Id == windowId) _resizeDrag = null;
        if (_quickSnapContext?.Window.Id == windowId) DismissQuickSnapOverlay();
    }

    public GridLayout ActiveLayoutForDisplay(string displayId)
    {
        var spaceId = _adapter.GetActiveWorkspace(displayId)?.Id;
        return _state.ResolveLayoutForWorkspace(displayId, spaceId);
    }

    // Shortcut dispatch
    public void HandleShortcutAction(ShortcutAction action)
    {
        if (action == ShortcutAction.TogglePause)
        {
            TogglePause(true);
            return;
        }
        if (_state.Settings.IsPaused) return;

        switch (action)
        {
            case ShortcutAction.MoveLeft: MoveFrontWindow(GridDirection.Left, true); break;
            case ShortcutAction.MoveRight: MoveFrontWindow(GridDirection.Right, true); break;
            case ShortcutAction.MoveUp: MoveFrontWindow(GridDirection.Up, true); break;
            case ShortcutAction.MoveDown: MoveFrontWindow(GridDirection.Down, true); break;
            case ShortcutAction.MoveToNextDisplay: MoveFrontWindowToAdjacentDisplay(1, true); break;
            case ShortcutAction.MoveToPreviousDisplay: MoveFrontWindowToAdjacentDisplay(-1, true); break;
            case ShortcutAction.MoveToNextDesktop: MoveFrontWindowToAdjacentDesktop(1, true); break;
            case ShortcutAction.MoveToPreviousDesktop: MoveFrontWindowToAdjacentDesktop(-1, true); break;
            case ShortcutAction.FocusLeft: _ = FocusNeighborAsync(GridDirection.Left); break;
            case ShortcutAction.FocusRight: _ = FocusNeighborAsync(GridDirection.Right); break;
            case ShortcutAction.FocusUp: _ = FocusNeighborAsync(GridDirection.Up); break;
            case ShortcutAction.FocusDown: _ = FocusNeighborAsync(GridDirection.Down); break;
            case ShortcutAction.SwapLeft: SwapFrontWindow(GridDirection.Left, true); break;
            case ShortcutAction.SwapRight: SwapFrontWindow(GridDirection.Right, true); break;
            case ShortcutAction.SwapUp: SwapFrontWindow(GridDirection.Up, true); break;
            case ShortcutAction.SwapDown: SwapFrontWindow(GridDirection.Down, true); break;
            case ShortcutAction.ExpandLeft: ExpandFrontWindow(GridDirection.Left, true); break;
            case ShortcutAction.ExpandRight: ExpandFrontWindow(GridDirection.Right, true); break;
            case ShortcutAction.ExpandUp: ExpandFrontWindow(GridDirection.Up, true); break;
            case ShortcutAction.ExpandDown: ExpandFrontWindow(GridDirection.Down, true); break;
            case ShortcutAction.ShrinkLeft: ShrinkFrontWindow(GridDirection.Left, true); break;
            case ShortcutAction.ShrinkRight: ShrinkFrontWindow(GridDirection.Right, true); break;
            case ShortcutAction.ShrinkUp: ShrinkFrontWindow(GridDirection.Up, true); break;
            case ShortcutAction.ShrinkDown: ShrinkFrontWindow(GridDirection.Down, true); break;
            case ShortcutAction.SnapLeftHalf: SnapFrontWindowHalf(GridDirection.Left, true); break;
            case ShortcutAction.SnapRightHalf: SnapFrontWindowHalf(GridDirection.Right, true); break;
            case ShortcutAction.SnapTopHalf: SnapFrontWindowHalf(GridDirection.Up, true); break;
            case ShortcutAction.SnapBottomHalf: SnapFrontWindowHalf(GridDirection.Down, true); break;
            case ShortcutAction.SnapTopLeftQuarter: SnapFrontWindowQuarter(GridDirection.Left, GridDirection.Up, true); break;
            case ShortcutAction.SnapTopRightQuarter: SnapFrontWindowQuarter(GridDirection.Right, GridDirection.Up, true); break;
            case ShortcutAction.SnapBottomLeftQuarter: SnapFrontWindowQuarter(GridDirection.Left, GridDirection.Down, true); break;
            case ShortcutAction.SnapBottomRightQuarter: SnapFrontWindowQuarter(GridDirection.Right, GridDirection.Down, true); break;
            case ShortcutAction.CenterWindow: CenterFrontWindow(true); break;
            case ShortcutAction.QuickSnapOverlay: ToggleQuickSnapOverlay(); break;
            case ShortcutAction.TileAllWindows: TileAllOpenWindows(true); break;
            case ShortcutAction.TileDwindle: TileAllOpenWindows(showFeedback: true, dwindle: true); break;
            case ShortcutAction.SnapFullGrid: SnapFrontWindowFullGrid(true); break;
            case ShortcutAction.UndoLastSnap: UndoLastSnap(true); break;
            case ShortcutAction.ToggleGridEditor:
                DismissQuickSnapOverlay();
                var disp = ResolveActiveDisplay();
                if (disp is not null)
                {
                    var spaceId = _adapter.GetActiveWorkspace(disp.Id)?.Id;
                    _adapter.ToggleGridEditor(disp, spaceId);
                }
                break;
            case ShortcutAction.CycleNextLayout: CycleNextLayout(true); break;
            case ShortcutAction.CyclePreviousLayout: CyclePreviousLayout(true); break;
            case ShortcutAction.ToggleLockGridLayout: ToggleLockGridLayout(true); break;
        }
    }

    public bool SnapWindow(
        ManagedWindowInfo window,
        SnapTarget target,
        GridLayout layout,
        DisplayInfo display,
        string? spaceId,
        GridRect? overrideUndoFrame = null,
        bool trackSnappedState = true)
    {
        if (IsAppExcluded(window.AppId) || !window.IsResizable) return false;

        var clamped = layout.ClampTarget(target);
        var targetFrame = FrameCalculator.RectForTarget(clamped, layout, display.WorkArea);
        var prior = overrideUndoFrame ?? _adapter.GetWindowFrame(window.Id) ?? window.Frame;
        var hasExisting = _snappedWindows.TryGetValue(window.Id, out var existing);
        var origW = hasExisting && existing!.OriginalWidth.HasValue ? existing.OriginalWidth : prior.Width;
        var origH = hasExisting && existing!.OriginalHeight.HasValue ? existing.OriginalHeight : prior.Height;
        _frameHistory.Record(prior, window.Id);

        var applied = _adapter.SetWindowFrame(window.Id, targetFrame, display.WorkArea);
        if (applied)
        {
            if (trackSnappedState)
            {
                RecordSnappedEntry(new SnappedWindowEntry(window.Id, window.AppId, display.Id, spaceId, clamped, origW, origH));
            }
            else
            {
                _snappedWindows.Remove(window.Id);
            }
        }
        return applied;
    }

    public bool SnapFrontWindow(SnapTarget target, bool showFeedback = false)
    {
        if (_state.Settings.IsPaused) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;
        var clamped = ctx.Value.Layout.ClampTarget(target);
        var ok = SnapWindow(ctx.Value.Window, clamped, ctx.Value.Layout, ctx.Value.Display, ctx.Value.SpaceId);
        if (ok && showFeedback)
        {
            EmitSnapFeedback(ctx.Value.Display, ctx.Value.Layout, clamped);
        }
        return ok;
    }

    public bool SnapFrontWindowHalf(GridDirection edge, bool showFeedback = false)
    {
        if (_state.Settings.IsPaused) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;
        var target = FrameCalculator.HalfTarget(edge, ctx.Value.Layout, ctx.Value.Display.WorkArea);
        return SnapFrontWindow(target, showFeedback);
    }

    public bool SnapFrontWindowQuarter(GridDirection horizontal, GridDirection vertical, bool showFeedback = false)
    {
        if (_state.Settings.IsPaused) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;
        var target = FrameCalculator.QuarterTarget(horizontal, vertical, ctx.Value.Layout, ctx.Value.Display.WorkArea);
        return SnapFrontWindow(target, showFeedback);
    }

    public bool SnapFrontWindowToTile(int oneBasedIndex, bool showFeedback = false)
    {
        if (_state.Settings.IsPaused) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;
        var target = FrameCalculator.TileTarget(oneBasedIndex, ctx.Value.Layout, ctx.Value.Display.WorkArea);
        return target is not null && SnapFrontWindow(target, showFeedback);
    }

    public bool CenterFrontWindow(bool showFeedback = false)
    {
        if (_state.Settings.IsPaused) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;
        var centered = FrameCalculator.CenteredRect(
            ctx.Value.Frame.Width,
            ctx.Value.Frame.Height,
            ctx.Value.Display.WorkArea,
            ctx.Value.Layout.OuterMargin);
        _frameHistory.Record(ctx.Value.Frame, ctx.Value.Window.Id);
        _snappedWindows.Remove(ctx.Value.Window.Id);
        var applied = _adapter.SetWindowFrame(ctx.Value.Window.Id, centered, ctx.Value.Display.WorkArea);
        if (applied && showFeedback)
        {
            EmitToast(
                ctx.Value.Display,
                TesserGridStrings.T("Centered Window"),
                string.IsNullOrEmpty(ctx.Value.Window.Title) ? ctx.Value.Window.AppId : ctx.Value.Window.Title);
        }
        return applied;
    }

    public bool ToggleQuickSnapOverlay()
    {
        if (_quickSnapContext is not null)
        {
            DismissQuickSnapOverlay();
            return false;
        }
        if (_state.Settings.IsPaused || IsGridEditorOpen) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;

        var initialTarget = ResolveSnappedTarget(ctx.Value.Window.Id, ctx.Value.Frame, ctx.Value.Display, ctx.Value.SpaceId, ctx.Value.Layout)
                            ?? FrameCalculator.NearestTarget(ctx.Value.Frame, ctx.Value.Layout, ctx.Value.Display.WorkArea);

        _quickSnapContext = new QuickSnapContext(ctx.Value.Window, ctx.Value.Display, ctx.Value.SpaceId, ctx.Value.Layout);
        _adapter.ShowQuickSnapOverlay(new QuickSnapOverlayState(
            ctx.Value.Display,
            ctx.Value.Layout,
            initialTarget,
            ActiveWorkspaceDisplayName(ctx.Value.Display.Id),
            string.IsNullOrEmpty(ctx.Value.Window.Title) ? ctx.Value.Window.AppId : ctx.Value.Window.Title,
            _state.Settings.OverlayOpacity));
        return true;
    }

    public bool CommitQuickSnapTarget(SnapTarget target, bool showFeedback = true)
    {
        var ctx = _quickSnapContext;
        DismissQuickSnapOverlay();
        if (ctx is null || _state.Settings.IsPaused) return false;
        var clamped = ctx.Layout.ClampTarget(target);
        var ok = SnapWindow(ctx.Window, clamped, ctx.Layout, ctx.Display, ctx.SpaceId);
        if (ok && showFeedback) EmitSnapFeedback(ctx.Display, ctx.Layout, clamped);
        return ok;
    }

    public void DismissQuickSnapOverlay()
    {
        if (_quickSnapContext is null) return;
        _quickSnapContext = null;
        _adapter.HideQuickSnapOverlay();
    }

    public int TileAllOpenWindows(bool showFeedback = false, bool dwindle = false)
    {
        if (_state.Settings.IsPaused) return 0;
        var display = ResolveActiveDisplay();
        if (display is null) return 0;
        var spaceId = _adapter.GetActiveWorkspace(display.Id)?.Id;
        var layout = _state.ResolveLayoutForWorkspace(display.Id, spaceId);
        var subtitle = dwindle ? "Dwindle" : layout.Name;

        var visible = _adapter.GetVisibleWindows(display.Id)
            .Where(w => !IsAppExcluded(w.AppId) && w.IsResizable)
            .ToList();
        if (visible.Count == 0)
        {
            if (showFeedback) EmitToast(display, TesserGridStrings.T("No Windows to Tile"), subtitle);
            return 0;
        }

        var focused = FocusedEligibleWindow();
        if (focused is not null)
        {
            var idx = visible.FindIndex(w => string.Equals(w.Id, focused.Id, StringComparison.Ordinal));
            if (idx > 0)
            {
                var item = visible[idx];
                visible.RemoveAt(idx);
                visible.Insert(0, item);
            }
        }

        if (dwindle)
        {
            var temporary = layout.Dwindle(visible.Count, display.WorkArea);
            if (temporary is null)
            {
                if (showFeedback) EmitToast(display, TesserGridStrings.T("Too Many Windows for Dwindle"), string.Empty);
                return 0;
            }
            layout = temporary;
        }

        var tiles = FrameCalculator.ResolveTiles(layout, display.WorkArea);
        if (tiles.Count == 0) return 0;

        var tiledCount = 0;
        for (var i = 0; i < visible.Count; i++)
        {
            var tile = tiles[i % tiles.Count];
            // Temporary Dwindle mosaic IDs have no meaning in the active saved grid.
            if (SnapWindow(visible[i], SnapTarget.FromTile(tile), layout, display, spaceId, trackSnappedState: !dwindle))
            {
                tiledCount++;
            }
        }

        if (showFeedback)
        {
            if (dwindle && tiledCount < visible.Count)
            {
                EmitToast(display, TesserGridStrings.Format("Tiled {0} of {1} Windows", tiledCount, visible.Count), subtitle);
                return tiledCount;
            }
            var heading = tiledCount == 0
                ? TesserGridStrings.T("No Windows to Tile")
                : tiledCount == 1
                    ? TesserGridStrings.T("Tiled 1 Window")
                    : TesserGridStrings.Format("Tiled {0} Windows", tiledCount);
            EmitToast(display, heading, subtitle);
        }
        return tiledCount;
    }

    // Directional Window Focus (serialized async queue with pause cancellation)

    public void CancelAllFocusTasks()
    {
        CancellationTokenSource oldCts;
        Task oldTail;
        lock (_focusQueueLock)
        {
            _focusSession = Guid.NewGuid();
            oldCts = _focusCts;
            oldTail = _focusTailTask;
            _focusCts = new CancellationTokenSource();
            _focusTailTask = Task.CompletedTask;
        }

        try { oldCts.Cancel(); } catch { /* ignore */ }
        _ = oldTail.ContinueWith(_ =>
        {
            try { oldCts.Dispose(); } catch { /* ignore */ }
        }, TaskScheduler.Default);
    }

    public Task EnqueueFocus(Func<CancellationToken, Task> operation)
    {
        Task previous;
        Guid session;
        CancellationToken ct;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_focusQueueLock)
        {
            previous = _focusTailTask;
            session = _focusSession;
            ct = _focusCts.Token;
            _focusTailTask = gate.Task;
        }

        return RunAsync();

        async Task RunAsync()
        {
            try
            {
                try { await previous; } catch { /* prior task failed or cancelled */ }
                if (session != _focusSession || _state.Settings.IsPaused || ct.IsCancellationRequested)
                {
                    return;
                }
                await operation(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Cancelled via pause or reset
            }
            finally
            {
                gate.TrySetResult();
            }
        }
    }

    public async Task<FocusNeighborResult> FocusNeighborAsync(GridDirection direction)
    {
        if (_state.Settings.IsPaused) return FocusNeighborResult.NoNeighbor;

        Guid session;
        lock (_focusQueueLock)
        {
            session = _focusSession;
        }

        var result = FocusNeighborResult.NoNeighbor;
        await EnqueueFocus(async ct =>
        {
            // Resolve the origin only after the previous activation has settled.
            if (session != _focusSession || _state.Settings.IsPaused || ct.IsCancellationRequested) return;

            var focused = FocusedEligibleWindow();
            if (focused is null) return;

            var originFrame = _adapter.GetWindowFrame(focused.Id) ?? focused.Frame;
            var displays = _adapter.GetDisplays();
            var display = DisplayHelpers.DisplayForWindowFrame(displays, originFrame)
                          ?? DisplayHelpers.PrimaryDisplay(displays);
            if (display is null) return;

            var candidates = _adapter.GetVisibleWindows(display.Id)
                .Where(w => !string.Equals(w.Id, focused.Id, StringComparison.Ordinal) &&
                            !IsAppExcluded(w.AppId) &&
                            w.IsResizable)
                .ToList();
            if (candidates.Count == 0)
            {
                result = FocusNeighborResult.NoNeighbor;
                return;
            }

            var frames = candidates
                .Select(c => _adapter.GetWindowFrame(c.Id) ?? c.Frame)
                .ToList();
            var neighborIdx = FrameCalculator.NeighborIndex(originFrame, direction, frames);
            if (!neighborIdx.HasValue)
            {
                result = FocusNeighborResult.NoNeighbor;
                return;
            }

            var target = candidates[neighborIdx.Value];
            var activated = await _adapter.FocusWindowAsync(target.Id, ct);
            if (ct.IsCancellationRequested || session != _focusSession || _state.Settings.IsPaused)
            {
                result = FocusNeighborResult.NoNeighbor;
                return;
            }

            if (activated)
            {
                result = FocusNeighborResult.Focused;
            }
            else
            {
                result = FocusNeighborResult.Failed;
                EmitToast(display, TesserGridStrings.T("Unable to Focus Window"), string.Empty);
            }
        });

        return result;
    }

    // Opt-In Automatic Window Tiling

    public bool IsInAutomaticMembership(string windowId)
    {
        if (string.IsNullOrEmpty(windowId)) return false;
        foreach (var membership in _automaticMembership.Values)
        {
            if (membership.WindowIds.Contains(windowId)) return true;
        }
        return false;
    }

    public void ResetAutomaticTilingMembership(bool captureBaseline = true)
    {
        _automaticMembership.Clear();
        if (captureBaseline && _state.Settings.AutomaticTiling && !_state.Settings.IsPaused)
        {
            // Capture the current baseline immediately without moving any windows.
            UpdateAutomaticTilingMembership();
        }
    }

    public int UpdateAutomaticTilingMembership()
    {
        if (!_state.Settings.AutomaticTiling ||
            _state.Settings.IsPaused ||
            IsGridEditorOpen ||
            IsQuickSnapOverlayOpen ||
            IsMoveDragActive ||
            IsResizeDragActive)
        {
            return 0;
        }

        var displays = _adapter.GetDisplays();
        if (displays.Count == 0) return 0;

        var rawCandidates = _adapter.GetAutomaticTilingCandidates();
        var grouped = new Dictionary<string, List<(ManagedWindowInfo Window, GridRect Frame)>>(StringComparer.Ordinal);
        var seenWindowIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var candidate in rawCandidates)
        {
            if (!seenWindowIds.Add(candidate.Id)) continue;
            if (IsAppExcluded(candidate.AppId) || !candidate.IsResizable) continue;
            var frame = _adapter.GetWindowFrame(candidate.Id) ?? candidate.Frame;
            var display = DisplayHelpers.DisplayForWindowFrame(displays, frame);
            if (display is null) continue;
            if (!grouped.TryGetValue(display.Id, out var list))
            {
                list = [];
                grouped[display.Id] = list;
            }
            list.Add((candidate, frame));
        }

        var focused = FocusedEligibleWindow();
        var tiledCount = 0;

        foreach (var display in displays)
        {
            var windows = grouped.TryGetValue(display.Id, out var list)
                ? list
                : new List<(ManagedWindowInfo Window, GridRect Frame)>();
            if (focused is not null && windows.Count > 1)
            {
                var idx = windows.FindIndex(entry => string.Equals(entry.Window.Id, focused.Id, StringComparison.Ordinal));
                if (idx > 0)
                {
                    var item = windows[idx];
                    windows.RemoveAt(idx);
                    windows.Insert(0, item);
                }
            }

            var spaceId = _adapter.GetActiveWorkspace(display.Id)?.Id;
            var membership = new AutomaticMembership(
                spaceId,
                new HashSet<string>(windows.Select(entry => entry.Window.Id), StringComparer.Ordinal));

            _automaticMembership.TryGetValue(display.Id, out var previous);
            if (membership.ShouldTile(previous))
            {
                tiledCount += ReflowAutomaticTiling(windows, display, spaceId);
            }

            // Always advance the membership baseline so unmovable windows or fully-reserved layouts
            // cannot trigger repeated reflows on subsequent lifecycle notifications.
            _automaticMembership[display.Id] = membership;
        }

        return tiledCount;
    }

    public static List<ResolvedTile> AvailableTiles(
        IReadOnlyList<ResolvedTile> tiles,
        IReadOnlyList<GridRect> reserving,
        double overlapTolerance = 4.0)
    {
        if (reserving.Count == 0) return tiles.ToList();

        var standardizedFrames = reserving.Select(f => f.Standardized()).ToList();
        var available = new List<ResolvedTile>(tiles.Count);
        foreach (var tile in tiles)
        {
            var tileRect = tile.Rect.Standardized();
            var isReserved = false;
            foreach (var frame in standardizedFrames)
            {
                if (FrameCalculator.SignificantlyOverlaps(tileRect, frame, overlapTolerance))
                {
                    isReserved = true;
                    break;
                }
            }
            if (!isReserved)
            {
                available.Add(tile);
            }
        }
        return available;
    }

    private int ReflowAutomaticTiling(
        List<(ManagedWindowInfo Window, GridRect Frame)> candidates,
        DisplayInfo display,
        string? spaceId)
    {
        var layout = _state.ResolveLayoutForWorkspace(display.Id, spaceId);
        var reserved = new List<GridRect>();
        var windowsToTile = new List<ManagedWindowInfo>();

        foreach (var (window, frame) in candidates)
        {
            if (_state.WindowRules.Count > 0 &&
                _state.MatchingWindowRule(window.AppId, window.Title) is not null)
            {
                reserved.Add(frame);
            }
            else
            {
                windowsToTile.Add(window);
            }
        }

        if (windowsToTile.Count == 0) return 0;

        var tiles = AvailableTiles(FrameCalculator.ResolveTiles(layout, display.WorkArea), reserved);
        if (tiles.Count == 0) return 0;

        var count = 0;
        var limit = Math.Min(windowsToTile.Count, tiles.Count);
        for (var i = 0; i < limit; i++)
        {
            if (SnapWindow(windowsToTile[i], tiles[i].Target, layout, display, spaceId))
            {
                count++;
            }
        }
        return count;
    }

    public bool SwapFrontWindow(GridDirection direction, bool showFeedback = false)
    {
        if (_state.Settings.IsPaused) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null || !ctx.Value.Window.IsResizable) return false;

        var bounds = ctx.Value.Display.WorkArea;
        var primaryTarget = ResolveSnappedTarget(ctx.Value.Window.Id, ctx.Value.Frame, ctx.Value.Display, ctx.Value.SpaceId, ctx.Value.Layout)
                            ?? FrameCalculator.NearestTarget(ctx.Value.Frame, ctx.Value.Layout, bounds);
        var primaryRect = FrameCalculator.RectForTarget(primaryTarget, ctx.Value.Layout, bounds);
        var desiredNeighborTarget = FrameCalculator.MovedTarget(primaryTarget, direction, ctx.Value.Layout, bounds);
        if (Equals(desiredNeighborTarget, primaryTarget)) return false;
        var desiredNeighborRect = FrameCalculator.RectForTarget(desiredNeighborTarget, ctx.Value.Layout, bounds);

        var candidates = new List<(ManagedWindowInfo Window, SnapTarget Target, GridRect Rect)>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { ctx.Value.Window.Id };

        foreach (var entry in AlignedSnappedWindows(ctx.Value.Display, ctx.Value.SpaceId, ctx.Value.Layout, ctx.Value.Window.Id))
        {
            if (!seen.Add(entry.WindowId)) continue;
            var clamped = ctx.Value.Layout.ClampTarget(entry.Target);
            if (Equals(clamped, primaryTarget)) continue;
            var liveFrame = _adapter.GetWindowFrame(entry.WindowId);
            if (!liveFrame.HasValue) continue;
            candidates.Add((
                new ManagedWindowInfo(entry.WindowId, entry.AppId, entry.AppId, liveFrame.Value, true, true),
                clamped,
                FrameCalculator.RectForTarget(clamped, ctx.Value.Layout, bounds)));
        }

        foreach (var visible in _adapter.GetVisibleWindows(ctx.Value.Display.Id))
        {
            if (!seen.Add(visible.Id)) continue;
            if (IsAppExcluded(visible.AppId) || !visible.IsResizable) continue;
            var frame = _adapter.GetWindowFrame(visible.Id) ?? visible.Frame;
            var target = FrameCalculator.NearestTarget(frame, ctx.Value.Layout, bounds);
            if (Equals(target, primaryTarget)) continue;
            candidates.Add((visible, target, FrameCalculator.RectForTarget(target, ctx.Value.Layout, bounds)));
        }

        bool IsStrictlyInDirection(GridRect rect) => direction switch
        {
            GridDirection.Left => rect.MidX < primaryRect.MidX - 2,
            GridDirection.Right => rect.MidX > primaryRect.MidX + 2,
            GridDirection.Up => rect.MidY < primaryRect.MidY - 2,
            _ => rect.MidY > primaryRect.MidY + 2,
        };

        var desiredArea = Math.Max(1.0, desiredNeighborRect.Area);
        (ManagedWindowInfo Window, SnapTarget Target, GridRect Rect)? chosen = null;

        foreach (var c in candidates)
        {
            if (Equals(c.Target, desiredNeighborTarget) && IsStrictlyInDirection(c.Rect))
            {
                chosen = c;
                break;
            }
        }
        if (!chosen.HasValue)
        {
            foreach (var c in candidates)
            {
                if (!IsStrictlyInDirection(c.Rect)) continue;
                var inter = c.Rect.Intersect(desiredNeighborRect);
                if (inter.HasValue && inter.Value.Area / desiredArea >= 0.40)
                {
                    chosen = c;
                    break;
                }
            }
        }
        if (!chosen.HasValue)
        {
            var bestScore = double.PositiveInfinity;
            foreach (var c in candidates)
            {
                var beyond = direction switch
                {
                    GridDirection.Left => c.Rect.MidX < primaryRect.MinX + 2,
                    GridDirection.Right => c.Rect.MidX > primaryRect.MaxX - 2,
                    GridDirection.Up => c.Rect.MidY < primaryRect.MinY + 2,
                    _ => c.Rect.MidY > primaryRect.MaxY - 2,
                };
                if (!beyond) continue;
                var score = DirectionalSwapScore(primaryRect, c.Rect, direction);
                if (score < bestScore)
                {
                    bestScore = score;
                    chosen = c;
                }
            }
        }

        if (!chosen.HasValue || Equals(chosen.Value.Target, primaryTarget))
        {
            if (showFeedback) EmitToast(ctx.Value.Display, TesserGridStrings.T("No Adjacent Window"), ctx.Value.Layout.Name);
            return false;
        }

        var movedPrimary = SnapWindow(ctx.Value.Window, chosen.Value.Target, ctx.Value.Layout, ctx.Value.Display, ctx.Value.SpaceId);
        var movedNeighbor = SnapWindow(chosen.Value.Window, primaryTarget, ctx.Value.Layout, ctx.Value.Display, ctx.Value.SpaceId);
        var swapped = movedPrimary || movedNeighbor;
        if (swapped && showFeedback) EmitSnapFeedback(ctx.Value.Display, ctx.Value.Layout, chosen.Value.Target);
        return swapped;
    }

    public bool SnapFrontWindowFullGrid(bool showFeedback = false)
    {
        var ctx = ResolveFocusedContext();
        return ctx is not null && SnapFrontWindow(ctx.Value.Layout.FullGridTarget, showFeedback);
    }

    public bool MoveFrontWindow(GridDirection dir, bool showFeedback = false) =>
        TransformFrontWindowTarget(showFeedback, (t, l, b) => FrameCalculator.MovedTarget(t, dir, l, b));

    public bool ExpandFrontWindow(GridDirection dir, bool showFeedback = false) =>
        TransformFrontWindowTarget(showFeedback, (t, l, b) => FrameCalculator.ExpandedTarget(t, dir, l, b));

    public bool ShrinkFrontWindow(GridDirection dir, bool showFeedback = false) =>
        TransformFrontWindowTarget(showFeedback, (t, l, b) => FrameCalculator.ShrunkTarget(t, dir, l, b));

    public bool MoveFrontWindowToAdjacentDisplay(int step, bool showFeedback = false)
    {
        var displays = _adapter.GetDisplays();
        var focused = FocusedEligibleWindow();
        if (focused is null) return false;

        var currentFrame = _adapter.GetWindowFrame(focused.Id) ?? focused.Frame;
        var srcDisplay = DisplayHelpers.DisplayForWindowFrame(displays, currentFrame) ?? DisplayHelpers.PrimaryDisplay(displays);
        if (srcDisplay is null) return false;

        var dstDisplay = DisplayHelpers.AdjacentDisplay(displays, srcDisplay, step);
        if (dstDisplay is null) return false;

        var srcSpace = _adapter.GetActiveWorkspace(srcDisplay.Id)?.Id;
        var dstSpace = _adapter.GetActiveWorkspace(dstDisplay.Id)?.Id;
        var srcLayout = _state.ResolveLayoutForWorkspace(srcDisplay.Id, srcSpace);
        var dstLayout = _state.ResolveLayoutForWorkspace(dstDisplay.Id, dstSpace);

        var srcTarget = FrameCalculator.NearestTarget(currentFrame, srcLayout, srcDisplay.WorkArea);
        SnapTarget dstTarget;
        if (srcLayout.Kind == dstLayout.Kind)
        {
            dstTarget = dstLayout.ClampTarget(srcTarget);
        }
        else
        {
            var sb = srcDisplay.WorkArea;
            var db = dstDisplay.WorkArea;
            var normX = sb.Width > 0 ? (currentFrame.X - sb.X) / sb.Width : 0;
            var normY = sb.Height > 0 ? (currentFrame.Y - sb.Y) / sb.Height : 0;
            var normW = sb.Width > 0 ? currentFrame.Width / sb.Width : 0.5;
            var normH = sb.Height > 0 ? currentFrame.Height / sb.Height : 0.5;
            var projected = new GridRect(
                db.X + normX * db.Width,
                db.Y + normY * db.Height,
                Math.Max(1, normW * db.Width),
                Math.Max(1, normH * db.Height));
            dstTarget = FrameCalculator.NearestTarget(projected, dstLayout, db);
        }

        var ok = SnapWindow(focused, dstTarget, dstLayout, dstDisplay, dstSpace);
        if (ok) ResetAutomaticTilingMembership();
        if (ok && showFeedback) EmitSnapFeedback(dstDisplay, dstLayout, dstTarget);
        return ok;
    }

    public bool UndoLastSnap(bool showFeedback = false)
    {
        if (_state.Settings.IsPaused) return false;
        var focused = FocusedEligibleWindow();
        if (focused is null) return false;
        var prev = _frameHistory.PopLast(focused.Id);
        if (!prev.HasValue) return false;

        _snappedWindows.Remove(focused.Id);
        var restored = _adapter.SetWindowFrame(focused.Id, prev.Value);
        if (restored && showFeedback)
        {
            var display = DisplayHelpers.DisplayForWindowFrame(_adapter.GetDisplays(), prev.Value)
                          ?? DisplayHelpers.PrimaryDisplay(_adapter.GetDisplays());
            if (display is not null)
            {
                EmitToast(display, TesserGridStrings.T("Restored Window"), string.IsNullOrEmpty(focused.Title) ? focused.AppId : focused.Title);
            }
        }
        return restored;
    }

    // Layout & settings mutations
    public void CycleNextLayout(bool showFeedback = false) => CycleLayout(1, showFeedback);

    public void CyclePreviousLayout(bool showFeedback = false) => CycleLayout(-1, showFeedback);

    public void CycleLayout(int step, bool showFeedback = false)
    {
        if (_state.Settings.IsPaused || IsGridEditorOpen || _state.Layouts.Count == 0) return;
        var display = ResolveActiveDisplay();
        if (display is null) return;
        var ws = _adapter.GetActiveWorkspace(display.Id);
        var current = _state.ResolveLayoutForWorkspace(display.Id, ws?.Id);
        var idx = _state.Layouts.ToList().FindIndex(l => string.Equals(l.Id, current.Id, StringComparison.Ordinal));
        var count = _state.Layouts.Count;
        var nextIdx = ((Math.Max(0, idx) + step) % count + count) % count;
        var next = _state.Layouts[nextIdx];

        SelectLayout(next.Id, display.Id, ws?.Id);
        if (showFeedback)
        {
            var label = ActiveWorkspaceDisplayName(display.Id);
            var prefix = !string.IsNullOrEmpty(label) ? $"{label} • " : "";
            var summary = next.IsMosaic
                ? $"Dynamic Mosaic • {next.SummaryLabel}"
                : $"{next.RowCount} rows × {next.ColumnCount} columns";
            EmitToast(display, next.Name, $"{prefix}{summary}");
        }
    }

    public bool TogglePause(bool showFeedback = false)
    {
        var nextPaused = !_state.Settings.IsPaused;
        if (nextPaused)
        {
            CancelAllFocusTasks();
            CancelDrag();
            DismissQuickSnapOverlay();
        }
        _state = _state with { Settings = _state.Settings with { IsPaused = nextPaused } };
        ResetAutomaticTilingMembership();
        _adapter.PersistState(_state);

        if (showFeedback)
        {
            var disp = ResolveActiveDisplay();
            if (disp is not null)
            {
                EmitToast(
                    disp,
                    nextPaused ? TesserGridStrings.T("TesserGrid Paused") : TesserGridStrings.T("TesserGrid Resumed"),
                    nextPaused
                        ? TesserGridStrings.T("Drag-to-snap, rules, and shortcuts suspended")
                        : TesserGridStrings.T("Window snapping and shortcuts active"));
            }
        }
        return nextPaused;
    }

    public bool ToggleLockGridLayout(bool showFeedback = false)
    {
        var nextLocked = !_state.Settings.LockGridLayout;
        _state = _state with { Settings = _state.Settings with { LockGridLayout = nextLocked } };
        _adapter.PersistState(_state);

        if (showFeedback)
        {
            var disp = ResolveActiveDisplay();
            if (disp is not null)
            {
                EmitToast(
                    disp,
                    nextLocked ? TesserGridStrings.T("Grid Layout Locked") : TesserGridStrings.T("Grid Layout Unlocked"),
                    nextLocked
                        ? TesserGridStrings.T("Dividers protected from accidental resize")
                        : TesserGridStrings.T("Linked window resizing resumed"));
            }
        }
        return nextLocked;
    }

    public void RealignAllDisplays()
    {
        ResetAutomaticTilingMembership();
        if (_state.Settings.IsPaused || !_state.Settings.AutoRealignOnDisplayChange) return;
        foreach (var display in _adapter.GetDisplays())
        {
            var spaceId = _adapter.GetActiveWorkspace(display.Id)?.Id;
            var layout = _state.ResolveLayoutForWorkspace(display.Id, spaceId);
            foreach (var entry in _snappedWindows.Values.ToList())
            {
                if (!string.Equals(entry.DisplayId, display.Id, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(spaceId) && !string.IsNullOrEmpty(entry.SpaceId) && !string.Equals(entry.SpaceId, spaceId, StringComparison.Ordinal)) continue;
                if (IsAppExcluded(entry.AppId)) continue;
                var live = _adapter.GetWindowFrame(entry.WindowId);
                if (!live.HasValue)
                {
                    _snappedWindows.Remove(entry.WindowId);
                    continue;
                }
                var clamped = layout.ClampTarget(entry.Target);
                var frame = FrameCalculator.RectForTarget(clamped, layout, display.WorkArea);
                _adapter.SetWindowFrame(entry.WindowId, frame, display.WorkArea);
                RecordSnappedEntry(entry with { SpaceId = spaceId ?? entry.SpaceId, Target = clamped });
            }
        }
    }

    public bool SelectLayout(string layoutId, string? displayId = null, string? spaceId = null)
    {
        var displays = _adapter.GetDisplays();
        var targetDisplay = (!string.IsNullOrEmpty(displayId)
            ? displays.FirstOrDefault(d => string.Equals(d.Id, displayId, StringComparison.Ordinal))
            : null) ?? ResolveActiveDisplay();
        var resolvedDisplayId = targetDisplay?.Id ?? displayId ?? "primary";
        var previous = _state.ResolveLayoutForWorkspace(resolvedDisplayId, spaceId);

        // Primary monitor default isolation: never overwrite DefaultLayoutId fallback!
        var assigned = _state.AssignLayout(layoutId, resolvedDisplayId, spaceId);
        if (assigned is null) return false;

        _state = assigned;
        _adapter.PersistState(_state);

        var updated = _state.ResolveLayoutForWorkspace(resolvedDisplayId, spaceId);
        if (targetDisplay is not null)
        {
            var activeSpace = _adapter.GetActiveWorkspace(targetDisplay.Id)?.Id;
            if (string.IsNullOrEmpty(spaceId) || string.Equals(spaceId, activeSpace, StringComparison.Ordinal))
            {
                RealignSnappedWindows(targetDisplay, spaceId ?? activeSpace, previous, updated);
            }
        }
        return true;
    }

    public void ClearWorkspaceOverride(string displayId, string spaceId)
    {
        var displays = _adapter.GetDisplays();
        var targetDisplay = displays.FirstOrDefault(d => string.Equals(d.Id, displayId, StringComparison.Ordinal));
        var previous = _state.ResolveLayoutForWorkspace(displayId, spaceId);
        _state = _state.ClearWorkspaceAssignment(displayId, spaceId);
        var updated = _state.ResolveLayoutForWorkspace(displayId, spaceId);
        _adapter.PersistState(_state);

        if (targetDisplay is not null &&
            string.Equals(spaceId, _adapter.GetActiveWorkspace(displayId)?.Id, StringComparison.Ordinal))
        {
            RealignSnappedWindows(targetDisplay, spaceId, previous, updated);
        }
    }

    public void SaveLayout(GridLayout layout, string displayId, string? spaceId)
    {
        var displays = _adapter.GetDisplays();
        var targetDisplay = displays.FirstOrDefault(d => string.Equals(d.Id, displayId, StringComparison.Ordinal));
        var previous = _state.ResolveLayoutForWorkspace(displayId, spaceId);

        var next = _state.UpsertLayout(layout);
        next = next.AssignLayout(layout.Id, displayId, spaceId) ?? next;
        _state = next;
        _adapter.PersistState(_state);

        if (targetDisplay is not null)
        {
            var activeSpace = _adapter.GetActiveWorkspace(displayId)?.Id;
            if (string.IsNullOrEmpty(spaceId) || string.Equals(spaceId, activeSpace, StringComparison.Ordinal))
            {
                RealignSnappedWindows(targetDisplay, spaceId ?? activeSpace, previous, layout);
            }
        }
    }

    public void SaveLayoutOnly(GridLayout layout, string displayId, string? spaceId)
    {
        var displays = _adapter.GetDisplays();
        var targetDisplay = displays.FirstOrDefault(d => string.Equals(d.Id, displayId, StringComparison.Ordinal));
        var previous = _state.ResolveLayoutForWorkspace(displayId, spaceId);

        _state = _state.UpsertLayout(layout);
        _adapter.PersistState(_state);

        if (targetDisplay is not null && string.Equals(previous.Id, layout.Id, StringComparison.Ordinal))
        {
            var activeSpace = _adapter.GetActiveWorkspace(displayId)?.Id;
            if (string.IsNullOrEmpty(spaceId) || string.Equals(spaceId, activeSpace, StringComparison.Ordinal))
            {
                RealignSnappedWindows(targetDisplay, spaceId ?? activeSpace, previous, layout);
            }
        }
    }

    public bool RemoveLayout(string layoutId)
    {
        var next = _state.DeleteLayout(layoutId);
        if (next is null) return false;
        _state = next;
        _adapter.PersistState(_state);
        return true;
    }

    public void ResetAllSettingsToDefaults()
    {
        _state = _state.ResetSettingsToDefaults();
        CancelAllFocusTasks();
        ResetAutomaticTilingMembership();
        _adapter.PersistState(_state);
    }

    public IReadOnlyList<GridLayout> ResetAllLayoutsToDefaults()
    {
        _state = _state.ResetLayoutsToDefaults();
        _adapter.PersistState(_state);
        return _state.Layouts;
    }

    public bool MutateActiveLayout(Func<GridLayout, GridLayout?> mutator)
    {
        var disp = ResolveActiveDisplay();
        if (disp is null) return false;
        var spaceId = _adapter.GetActiveWorkspace(disp.Id)?.Id;
        var current = _state.ResolveLayoutForWorkspace(disp.Id, spaceId);
        var updated = mutator(current);
        if (updated is null || GridLayout.LayoutsEqual(current, updated)) return false;
        SaveLayout(updated, disp.Id, spaceId);
        return true;
    }

    public bool AddTrackToActiveLayout(TrackAxis axis) => MutateActiveLayout(l => l.AddTrack(axis));
    public bool RemoveTrackFromActiveLayout(TrackAxis axis) => MutateActiveLayout(l => l.RemoveTrack(axis));
    public bool EqualizeActiveLayout() => MutateActiveLayout(l => l.Equalize());
    public bool SetActiveWindowGap(double gap) => double.IsFinite(gap) && MutateActiveLayout(l => l with { CellGap = Math.Clamp(gap, 0, 48) });
    public bool SetActiveOuterMargin(double margin) => double.IsFinite(margin) && MutateActiveLayout(l => l with { OuterMargin = Math.Clamp(margin, 0, 48) });

    // Interactive Drag-to-Snap
    public bool BeginMoveDrag(ManagedWindowInfo window, long? nowMs = null)
    {
        CancelDrag();
        var s = _state.Settings;
        if (s.IsPaused || IsAppExcluded(window.AppId)) return false;
        if (!s.EnableDragToSnap && !(s.RestoreSizeOnUnsnap && _snappedWindows.ContainsKey(window.Id)))
        {
            return false;
        }
        var initial = _adapter.GetWindowFrame(window.Id) ?? window.Frame;
        _moveDrag = new MoveDragSession
        {
            Window = window,
            InitialFrame = initial,
            StartedAtMs = nowMs ?? Environment.TickCount64,
        };
        return true;
    }

    public void UpdateMoveDrag(GridPoint pointer, ModifierState modifiers, long? nowMs = null)
    {
        var session = _moveDrag;
        if (session is null || session.IsCancelled) return;

        var s = _state.Settings;
        if (s.IsPaused || !s.EnableDragToSnap)
        {
            if (session.IsOverlayShowing)
            {
                _adapter.HideOverlay();
                session.IsOverlayShowing = false;
                session.ActiveTarget = null;
                session.SweepAnchorTarget = null;
            }
            return;
        }

        var displays = _adapter.GetDisplays();
        var display = DisplayHelpers.DisplayContainingPoint(displays, pointer) ?? DisplayHelpers.PrimaryDisplay(displays);
        if (display is null) return;

        var modifierTriggerActive = DisplayHelpers.IsTriggerActive(s.DragTrigger, modifiers);

        if (modifierTriggerActive &&
            s.DragTrigger == DragTriggerModifier.None &&
            s.DragActivationDelayMs > 0 &&
            !session.IsOverlayShowing &&
            (nowMs ?? Environment.TickCount64) - session.StartedAtMs < s.DragActivationDelayMs)
        {
            return;
        }

        var edgeTriggeredMode = false;
        GridDirection? activeEdgeDirection = null;
        if (!modifierTriggerActive && s.EnableEdgeSnapping)
        {
            const double edgeMargin = 8.0;
            var bounds = display.WorkArea;
            if (pointer.Y <= bounds.MinY + edgeMargin)
            {
                session.IsEdgeOverlayTriggered = true;
            }
            if (session.IsEdgeOverlayTriggered)
            {
                edgeTriggeredMode = true;
            }
            else if (pointer.X <= bounds.MinX + edgeMargin)
            {
                activeEdgeDirection = GridDirection.Left;
            }
            else if (pointer.X >= bounds.MaxX - edgeMargin)
            {
                activeEdgeDirection = GridDirection.Right;
            }
        }
        else if (modifierTriggerActive)
        {
            session.IsEdgeOverlayTriggered = false;
        }
        session.EdgeSnapDirection = activeEdgeDirection;

        if (!modifierTriggerActive && !edgeTriggeredMode && !activeEdgeDirection.HasValue)
        {
            if (session.IsOverlayShowing)
            {
                _adapter.HideOverlay();
                session.IsOverlayShowing = false;
                session.ActiveTarget = null;
                session.SweepAnchorTarget = null;
            }
            return;
        }

        var ws = _adapter.GetActiveWorkspace(display.Id);
        var layout = _state.ResolveLayoutForWorkspace(display.Id, ws?.Id);
        if (session.ActiveDisplay?.Id != display.Id)
        {
            session.SweepAnchorTarget = null;
            session.ActiveTarget = null;
        }

        var (sweepMod, sweepLabel) = ModifierLabels.ResolveSecondarySweepModifier(s.DragTrigger, s.SweepModifier);
        var isSweeping = (modifierTriggerActive || edgeTriggeredMode) && DisplayHelpers.IsModifierPressed(sweepMod, modifiers);

        SnapTarget? resolved;
        if (activeEdgeDirection.HasValue)
        {
            session.SweepAnchorTarget = null;
            resolved = FrameCalculator.HalfTarget(activeEdgeDirection.Value, layout, display.WorkArea);
        }
        else if (isSweeping)
        {
            var single = ZoneHitTester.HitTestTarget(pointer, layout, display.WorkArea, 0, true);
            session.SweepAnchorTarget ??= session.ActiveTarget ?? single;
            resolved = session.SweepAnchorTarget is not null && single is not null
                ? FrameCalculator.UnionTarget(session.SweepAnchorTarget, single, layout, display.WorkArea)
                : single;
        }
        else
        {
            session.SweepAnchorTarget = null;
            var threshold = s.EnableDividerAutoSpan ? s.DividerSpanThreshold : 0;
            resolved = ZoneHitTester.HitTestTarget(pointer, layout, display.WorkArea, threshold, true);
        }

        var targetChanged = !Equals(session.ActiveTarget, resolved);
        var displayChanged = session.ActiveDisplay?.Id != display.Id;
        session.ActiveDisplay = display;
        session.ActiveTarget = resolved;

        if (!session.IsOverlayShowing || targetChanged || displayChanged || isSweeping)
        {
            session.IsOverlayShowing = true;
            _adapter.ShowDragOverlay(new OverlayState(
                display,
                layout,
                resolved,
                isSweeping,
                edgeTriggeredMode || activeEdgeDirection.HasValue ? DragTriggerModifier.None : s.DragTrigger,
                sweepLabel,
                ActiveWorkspaceDisplayName(display.Id),
                s.LockGridLayout,
                s.OverlayOpacity));
        }
    }

    public void CancelActiveDragOverlay()
    {
        if (_moveDrag is null) return;
        _moveDrag.IsCancelled = true;
        _moveDrag.IsOverlayShowing = false;
        _moveDrag.ActiveTarget = null;
        _moveDrag.SweepAnchorTarget = null;
        _moveDrag.IsEdgeOverlayTriggered = false;
        _moveDrag.EdgeSnapDirection = null;
        _adapter.HideOverlay();
    }

    public bool EndMoveDrag(ModifierState modifiers, GridPoint? pointer = null)
    {
        var session = _moveDrag;
        _moveDrag = null;
        _adapter.HideOverlay();

        if (session is null) return false;
        var s = _state.Settings;
        var canCommit = !s.IsPaused &&
                        s.EnableDragToSnap &&
                        !session.IsCancelled &&
                        session.IsOverlayShowing &&
                        (DisplayHelpers.IsTriggerActive(s.DragTrigger, modifiers) ||
                         session.IsEdgeOverlayTriggered ||
                         session.EdgeSnapDirection.HasValue) &&
                        session.ActiveDisplay is not null &&
                        session.ActiveTarget is not null;

        if (canCommit)
        {
            var spaceId = _adapter.GetActiveWorkspace(session.ActiveDisplay!.Id)?.Id;
            var layout = _state.ResolveLayoutForWorkspace(session.ActiveDisplay!.Id, spaceId);
            return SnapWindow(session.Window, session.ActiveTarget!, layout, session.ActiveDisplay!, spaceId, session.InitialFrame);
        }

        if (_snappedWindows.Remove(session.Window.Id, out var existing) &&
            !session.IsCancelled &&
            !s.IsPaused &&
            s.RestoreSizeOnUnsnap &&
            existing.OriginalWidth.HasValue &&
            existing.OriginalHeight.HasValue &&
            session.Window.IsResizable)
        {
            RestoreSizeOnUnsnap(session.Window, existing.OriginalWidth.Value, existing.OriginalHeight.Value, pointer);
        }
        return false;
    }

    public void CancelDrag()
    {
        if (_moveDrag is not null)
        {
            _moveDrag.IsCancelled = true;
            _moveDrag = null;
            _adapter.HideOverlay();
        }
        _resizeDrag = null;
    }

    // Linked Window Resizing
    public bool BeginResizeDrag(ManagedWindowInfo window, ModifierState modifiers)
    {
        _resizeDrag = null;
        var s = _state.Settings;
        if (s.IsPaused || !s.EnableLinkedWindowResizing || s.LockGridLayout || IsAppExcluded(window.AppId) || ShouldSuppressLinkedResize(modifiers))
        {
            return false;
        }

        var initialFrame = _adapter.GetWindowFrame(window.Id) ?? window.Frame;
        var display = DisplayHelpers.DisplayForWindowFrame(_adapter.GetDisplays(), initialFrame);
        if (display is null) return false;

        var spaceId = _adapter.GetActiveWorkspace(display.Id)?.Id;
        var layout = _state.ResolveLayoutForWorkspace(display.Id, spaceId);
        var windowTarget = ResolveSnappedTarget(window.Id, initialFrame, display, spaceId, layout);
        if (windowTarget is null) return false;

        var neighbors = AlignedSnappedWindows(display, spaceId, layout, window.Id);
        _resizeDrag = new ResizeDragSession
        {
            Window = window,
            InitialFrame = initialFrame,
            Display = display,
            SpaceId = spaceId,
            BaseLayout = layout,
            LatestLayout = layout,
            WindowTarget = windowTarget,
            Neighbors = neighbors,
        };
        return true;
    }

    public bool UpdateResizeDrag(GridRect liveFrame, ModifierState modifiers)
    {
        var session = _resizeDrag;
        if (session is null) return false;
        if (_state.Settings.LockGridLayout || ShouldSuppressLinkedResize(modifiers)) return false;

        var result = LinkedResizeCalculator.ApplyTargetResize(
            session.InitialFrame,
            liveFrame,
            session.WindowTarget,
            session.BaseLayout,
            session.Display.WorkArea);
        if (result is null || GridLayout.LayoutsEqual(result.UpdatedLayout, session.LatestLayout)) return false;

        session.LatestLayout = result.UpdatedLayout;
        if (result.MovedColumnDivider.HasValue) session.MovedColumnDivider = result.MovedColumnDivider;
        if (result.MovedRowDivider.HasValue) session.MovedRowDivider = result.MovedRowDivider;
        foreach (var id in result.MovedSplitIds) session.MovedSplitIds.Add(id);

        var aggregate = new LinkedResizeResult(
            result.UpdatedLayout,
            session.MovedColumnDivider,
            session.MovedRowDivider,
            session.MovedSplitIds.ToArray());

        foreach (var neighbor in session.Neighbors)
        {
            if (LinkedResizeCalculator.TargetAffectedByResize(neighbor.Target, aggregate, session.BaseLayout))
            {
                var frame = FrameCalculator.RectForTarget(neighbor.Target, result.UpdatedLayout, session.Display.WorkArea);
                _adapter.SetWindowFrame(neighbor.WindowId, frame, session.Display.WorkArea);
            }
        }

        ApplyLiveLayoutUpdate(result.UpdatedLayout, session.Display.Id, session.SpaceId, persist: false);
        return true;
    }

    public bool EndResizeDrag(GridRect? finalFrame = null, ModifierState? modifiers = null)
    {
        var session = _resizeDrag;
        if (session is null) return false;
        if (finalFrame.HasValue && modifiers.HasValue)
        {
            UpdateResizeDrag(finalFrame.Value, modifiers.Value);
        }
        _resizeDrag = null;

        if (!_state.Settings.LockGridLayout && !GridLayout.LayoutsEqual(session.LatestLayout, session.BaseLayout))
        {
            ApplyLiveLayoutUpdate(session.LatestLayout, session.Display.Id, session.SpaceId, persist: true);
            return true;
        }
        return false;
    }

    // Helpers
    private bool ShouldSuppressLinkedResize(ModifierState modifiers)
    {
        var s = _state.Settings;
        if (s.LockGridLayout) return true;
        var (sweepMod, _) = ModifierLabels.ResolveSecondarySweepModifier(s.DragTrigger, s.SweepModifier);
        if (DisplayHelpers.IsModifierPressed(sweepMod, modifiers)) return true;
        if (s.EnableDragToSnap && s.DragTrigger != DragTriggerModifier.None && DisplayHelpers.IsTriggerActive(s.DragTrigger, modifiers))
        {
            return true;
        }
        return false;
    }

    private void ApplyLiveLayoutUpdate(GridLayout updated, string displayId, string? spaceId, bool persist)
    {
        var next = _state.UpsertLayout(updated);
        next = next.AssignLayout(updated.Id, displayId, spaceId) ?? next;
        _state = next;
        if (persist) _adapter.PersistState(_state);
    }

    private ManagedWindowInfo? FocusedEligibleWindow()
    {
        var win = _adapter.GetFocusedWindow();
        return win is null || IsAppExcluded(win.AppId) ? null : win;
    }

    public DisplayInfo? ResolveActiveDisplay()
    {
        var displays = _adapter.GetDisplays();
        var focused = _adapter.GetFocusedWindow();
        if (focused is not null)
        {
            var frame = _adapter.GetWindowFrame(focused.Id) ?? focused.Frame;
            return DisplayHelpers.DisplayForWindowFrame(displays, frame) ?? DisplayHelpers.PrimaryDisplay(displays);
        }
        return DisplayHelpers.PrimaryDisplay(displays);
    }

    private (ManagedWindowInfo Window, GridRect Frame, DisplayInfo Display, string? SpaceId, GridLayout Layout)? ResolveFocusedContext()
    {
        var win = FocusedEligibleWindow();
        if (win is null) return null;
        var frame = _adapter.GetWindowFrame(win.Id) ?? win.Frame;
        var displays = _adapter.GetDisplays();
        var disp = DisplayHelpers.DisplayForWindowFrame(displays, frame) ?? DisplayHelpers.PrimaryDisplay(displays);
        if (disp is null) return null;
        var spaceId = _adapter.GetActiveWorkspace(disp.Id)?.Id;
        var layout = _state.ResolveLayoutForWorkspace(disp.Id, spaceId);
        return (win, frame, disp, spaceId, layout);
    }

    private void EmitSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target)
    {
        if (_state.Settings.ShowVisualFeedback)
        {
            _adapter.FlashSnapFeedback(display, layout, target);
        }
    }

    private void EmitToast(DisplayInfo display, string title, string subtitle)
    {
        if (_state.Settings.ShowVisualFeedback)
        {
            _adapter.FlashToast(display, title, subtitle);
        }
    }

    private void RecordSnappedEntry(SnappedWindowEntry entry)
    {
        var isNew = !_snappedWindows.ContainsKey(entry.WindowId);
        _snappedWindows[entry.WindowId] = entry;
        if (isNew)
        {
            _snappedWindowOrder.Enqueue(entry.WindowId);
            while (_snappedWindows.Count > MaxSnappedWindowEntries && _snappedWindowOrder.Count > 0)
            {
                var oldest = _snappedWindowOrder.Dequeue();
                _snappedWindows.Remove(oldest);
            }
        }
    }

    private void RecordRuleAppliedWindow(string windowId)
    {
        if (_ruleAppliedWindowIds.Add(windowId))
        {
            _ruleAppliedOrder.Enqueue(windowId);
            while (_ruleAppliedWindowIds.Count > MaxRuleAppliedWindowIds && _ruleAppliedOrder.Count > 0)
            {
                var oldest = _ruleAppliedOrder.Dequeue();
                _ruleAppliedWindowIds.Remove(oldest);
            }
        }
    }

    private void RestoreSizeOnUnsnap(ManagedWindowInfo window, double origW, double origH, GridPoint? pointer)
    {
        var live = _adapter.GetWindowFrame(window.Id) ?? window.Frame;
        var displays = _adapter.GetDisplays();
        var dropDisplay = (pointer.HasValue ? DisplayHelpers.DisplayContainingPoint(displays, pointer.Value) : null)
                          ?? DisplayHelpers.DisplayForWindowFrame(displays, live)
                          ?? DisplayHelpers.PrimaryDisplay(displays);

        var bounds = dropDisplay?.WorkArea;
        var restoredW = bounds.HasValue ? Math.Min(origW, Math.Max(1.0, bounds.Value.Width)) : origW;
        var restoredH = bounds.HasValue ? Math.Min(origH, Math.Max(1.0, bounds.Value.Height)) : origH;

        if (Math.Abs(live.Width - restoredW) <= 4.0 && Math.Abs(live.Height - restoredH) <= 4.0)
        {
            return;
        }

        var ptrX = pointer?.X ?? live.MidX;
        var fracX = live.Width > 1.0 ? Math.Clamp((ptrX - live.MinX) / live.Width, 0.1, 0.9) : 0.5;
        var newX = Math.Round(ptrX - fracX * restoredW, MidpointRounding.AwayFromZero);
        var newY = Math.Round(live.MinY, MidpointRounding.AwayFromZero);

        if (bounds.HasValue)
        {
            var b = bounds.Value;
            newX = Math.Clamp(newX, b.MinX, Math.Max(b.MinX, b.MaxX - restoredW));
            newY = Math.Clamp(newY, b.MinY, Math.Max(b.MinY, b.MaxY - restoredH));
        }

        _adapter.SetWindowFrame(
            window.Id,
            new GridRect(
                newX,
                newY,
                Math.Max(1.0, Math.Round(restoredW, MidpointRounding.AwayFromZero)),
                Math.Max(1.0, Math.Round(restoredH, MidpointRounding.AwayFromZero))),
            bounds);
    }

    private static bool ExcludedListsEqual(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var setA = new HashSet<string>(
            a.Select(s => s.Trim()).Where(s => s.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        var setB = new HashSet<string>(
            b.Select(s => s.Trim()).Where(s => s.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        return setA.SetEquals(setB);
    }

    private void PruneExcludedSnappedWindows()
    {
        var toRemove = _snappedWindows
            .Where(kv => IsAppExcluded(kv.Value.AppId))
            .Select(kv => kv.Key)
            .ToList();
        foreach (var id in toRemove)
        {
            _snappedWindows.Remove(id);
        }
    }

    private static double DirectionalSwapScore(GridRect origin, GridRect candidate, GridDirection direction) =>
        FrameCalculator.DirectionalScore(origin, candidate, direction);

    private bool TransformFrontWindowTarget(
        bool showFeedback,
        Func<SnapTarget, GridLayout, GridRect, SnapTarget> transform)
    {
        if (_state.Settings.IsPaused) return false;
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;
        var current = FrameCalculator.NearestTarget(ctx.Value.Frame, ctx.Value.Layout, ctx.Value.Display.WorkArea);
        var next = transform(current, ctx.Value.Layout, ctx.Value.Display.WorkArea);
        var ok = SnapWindow(ctx.Value.Window, next, ctx.Value.Layout, ctx.Value.Display, ctx.Value.SpaceId);
        if (ok && showFeedback) EmitSnapFeedback(ctx.Value.Display, ctx.Value.Layout, next);
        return ok;
    }

    private SnapTarget? ResolveSnappedTarget(
        string windowId,
        GridRect initialFrame,
        DisplayInfo display,
        string? spaceId,
        GridLayout layout,
        double tolerance = 24.0)
    {
        if (_snappedWindows.TryGetValue(windowId, out var tracked) &&
            string.Equals(tracked.DisplayId, display.Id, StringComparison.Ordinal) &&
            (spaceId is null || tracked.SpaceId is null || string.Equals(tracked.SpaceId, spaceId, StringComparison.Ordinal)))
        {
            var clamped = layout.ClampTarget(tracked.Target);
            var expected = FrameCalculator.RectForTarget(clamped, layout, display.WorkArea);
            if (GridRect.FramesAlign(initialFrame, expected, tolerance)) return clamped;
        }

        var inferred = FrameCalculator.NearestTarget(initialFrame, layout, display.WorkArea);
        var exp = FrameCalculator.RectForTarget(inferred, layout, display.WorkArea);
        return GridRect.FramesAlign(initialFrame, exp, Math.Min(tolerance, 16.0)) ? inferred : null;
    }

    private List<SnappedWindowEntry> AlignedSnappedWindows(
        DisplayInfo display,
        string? spaceId,
        GridLayout layout,
        string? excludingWindowId = null,
        double tolerance = 28.0)
    {
        var aligned = new List<SnappedWindowEntry>();
        var stale = new List<string>();
        foreach (var (winId, entry) in _snappedWindows)
        {
            if (winId == excludingWindowId || !string.Equals(entry.DisplayId, display.Id, StringComparison.Ordinal)) continue;
            if (!string.IsNullOrEmpty(spaceId) && !string.IsNullOrEmpty(entry.SpaceId) && !string.Equals(entry.SpaceId, spaceId, StringComparison.Ordinal)) continue;
            if (IsAppExcluded(entry.AppId)) continue;

            var live = _adapter.GetWindowFrame(winId);
            if (!live.HasValue)
            {
                stale.Add(winId);
                continue;
            }
            var expected = FrameCalculator.RectForTarget(entry.Target, layout, display.WorkArea);
            if (GridRect.FramesAlign(live.Value, expected, tolerance))
            {
                aligned.Add(entry);
            }
        }
        foreach (var id in stale) _snappedWindows.Remove(id);
        return aligned;
    }

    private void RealignSnappedWindows(
        DisplayInfo display,
        string? spaceId,
        GridLayout previousLayout,
        GridLayout updatedLayout)
    {
        var aligned = AlignedSnappedWindows(display, spaceId, previousLayout);
        var kindChanged = previousLayout.Kind != updatedLayout.Kind;
        foreach (var entry in aligned)
        {
            var live = _adapter.GetWindowFrame(entry.WindowId);
            var mapped = kindChanged && live.HasValue
                ? FrameCalculator.NearestTarget(live.Value, updatedLayout, display.WorkArea)
                : updatedLayout.ClampTarget(entry.Target);
            var frame = FrameCalculator.RectForTarget(mapped, updatedLayout, display.WorkArea);
            _adapter.SetWindowFrame(entry.WindowId, frame, display.WorkArea);
            RecordSnappedEntry(entry with { SpaceId = spaceId ?? entry.SpaceId, Target = mapped });
        }
    }
}
