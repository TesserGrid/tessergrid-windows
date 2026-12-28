using TesserGrid.Core.Geometry;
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
    bool IsGridLocked);

public interface IPlatformAdapter
{
    IReadOnlyList<DisplayInfo> GetDisplays();
    WorkspaceInfo? GetActiveWorkspace(string? displayId = null);
    IReadOnlyList<WorkspaceInfo> GetWorkspaces(string? displayId = null);
    ManagedWindowInfo? GetFocusedWindow();
    GridRect? GetWindowFrame(string windowId);
    bool SetWindowFrame(string windowId, GridRect frame, GridRect? constrainBounds = null);
    void PersistState(WorkspaceState state);
    void ShowDragOverlay(OverlayState overlay);
    void HideOverlay();
    void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target);
    void FlashToast(DisplayInfo display, string title, string subtitle);
    void ToggleGridEditor(DisplayInfo display, string? spaceId);
    bool SwitchToWorkspace(string spaceId) => false;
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
    private sealed record SnappedWindowEntry(
        string WindowId,
        string AppId,
        string DisplayId,
        string? SpaceId,
        SnapTarget Target);

    private sealed class MoveDragSession
    {
        public required ManagedWindowInfo Window { get; init; }
        public required GridRect InitialFrame { get; init; }
        public bool IsOverlayShowing { get; set; }
        public bool IsCancelled { get; set; }
        public DisplayInfo? ActiveDisplay { get; set; }
        public SnapTarget? ActiveTarget { get; set; }
        public SnapTarget? SweepAnchorTarget { get; set; }
    }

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
    private MoveDragSession? _moveDrag;
    private ResizeDragSession? _resizeDrag;

    public TesserGridController(WorkspaceState initialState, IPlatformAdapter adapter)
    {
        _state = initialState;
        _adapter = adapter;
    }

    public WorkspaceState State => _state;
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

    public void SetShortcut(ShortcutAction action, ShortcutBinding? binding)
    {
        var next = _state;
        if (binding is not null)
        {
            next = next.RemoveDuplicateShortcuts(binding, excludingAction: action);
        }
        var map = new Dictionary<ShortcutAction, ShortcutBinding>(next.Settings.Shortcuts);
        if (binding is null) map.Remove(action);
        else map[action] = binding;
        _state = next with { Settings = next.Settings with { Shortcuts = map } };
        _adapter.PersistState(_state);
    }

    public LogicalWorkspace CreateLogicalWorkspace(
        string name,
        string? symbolName = null,
        string? layoutId = null,
        IEnumerable<string>? assignedAppIdentifiers = null,
        bool hideOtherApps = true,
        ShortcutBinding? shortcut = null)
    {
        var workspace = LogicalWorkspace.Create(
            name: name,
            symbolName: symbolName,
            layoutId: layoutId,
            assignedAppIdentifiers: assignedAppIdentifiers,
            hideOtherApps: hideOtherApps,
            shortcut: shortcut);
        var next = _state;
        if (workspace.Shortcut is not null)
        {
            next = next.RemoveDuplicateShortcuts(workspace.Shortcut, excludingWorkspaceId: workspace.Id);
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
            var assigned = new HashSet<string>(workspace.AssignedAppIdentifiers, StringComparer.OrdinalIgnoreCase);
            var excluded = new HashSet<string>(_state.Settings.ExcludedAppIdentifiers, StringComparer.OrdinalIgnoreCase);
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
            _adapter.FlashToast(targetDisplay, workspace.DisplayName, string.Join(" • ", parts));
        }

        return true;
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
                _adapter.FlashToast(targetDisplay, title, "Already active");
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
            _adapter.FlashToast(targetDisplay, title, layout.Name);
        }
        return true;
    }

    public void SetGridEditorOpen(bool open) => IsGridEditorOpen = open;

    public void ReplaceState(WorkspaceState nextState, bool persist = true)
    {
        _state = nextState;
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
        _frameHistory.Clear(windowId);
        if (_moveDrag?.Window.Id == windowId) CancelDrag();
        if (_resizeDrag?.Window.Id == windowId) _resizeDrag = null;
    }

    public GridLayout ActiveLayoutForDisplay(string displayId)
    {
        var spaceId = _adapter.GetActiveWorkspace(displayId)?.Id;
        return _state.ResolveLayoutForWorkspace(displayId, spaceId);
    }

    // Shortcut dispatch
    public void HandleShortcutAction(ShortcutAction action)
    {
        switch (action)
        {
            case ShortcutAction.MoveLeft: MoveFrontWindow(GridDirection.Left, true); break;
            case ShortcutAction.MoveRight: MoveFrontWindow(GridDirection.Right, true); break;
            case ShortcutAction.MoveUp: MoveFrontWindow(GridDirection.Up, true); break;
            case ShortcutAction.MoveDown: MoveFrontWindow(GridDirection.Down, true); break;
            case ShortcutAction.MoveToNextDisplay: MoveFrontWindowToAdjacentDisplay(1, true); break;
            case ShortcutAction.MoveToPreviousDisplay: MoveFrontWindowToAdjacentDisplay(-1, true); break;
            case ShortcutAction.ExpandLeft: ExpandFrontWindow(GridDirection.Left, true); break;
            case ShortcutAction.ExpandRight: ExpandFrontWindow(GridDirection.Right, true); break;
            case ShortcutAction.ExpandUp: ExpandFrontWindow(GridDirection.Up, true); break;
            case ShortcutAction.ExpandDown: ExpandFrontWindow(GridDirection.Down, true); break;
            case ShortcutAction.ShrinkLeft: ShrinkFrontWindow(GridDirection.Left, true); break;
            case ShortcutAction.ShrinkRight: ShrinkFrontWindow(GridDirection.Right, true); break;
            case ShortcutAction.ShrinkUp: ShrinkFrontWindow(GridDirection.Up, true); break;
            case ShortcutAction.ShrinkDown: ShrinkFrontWindow(GridDirection.Down, true); break;
            case ShortcutAction.SnapFullGrid: SnapFrontWindowFullGrid(true); break;
            case ShortcutAction.UndoLastSnap: UndoLastSnap(true); break;
            case ShortcutAction.ToggleGridEditor:
                var disp = ResolveActiveDisplay();
                if (disp is not null)
                {
                    var spaceId = _adapter.GetActiveWorkspace(disp.Id)?.Id;
                    _adapter.ToggleGridEditor(disp, spaceId);
                }
                break;
            case ShortcutAction.CycleNextLayout: CycleNextLayout(true); break;
            case ShortcutAction.ToggleLockGridLayout: ToggleLockGridLayout(true); break;
        }
    }

    public bool SnapWindow(
        ManagedWindowInfo window,
        SnapTarget target,
        GridLayout layout,
        DisplayInfo display,
        string? spaceId,
        GridRect? overrideUndoFrame = null)
    {
        if (IsAppExcluded(window.AppId)) return false;

        var clamped = layout.ClampTarget(target);
        var targetFrame = FrameCalculator.RectForTarget(clamped, layout, display.WorkArea);
        var prior = overrideUndoFrame ?? _adapter.GetWindowFrame(window.Id) ?? window.Frame;
        _frameHistory.Record(prior, window.Id);

        var applied = _adapter.SetWindowFrame(window.Id, targetFrame, display.WorkArea);
        if (applied)
        {
            _snappedWindows[window.Id] = new SnappedWindowEntry(window.Id, window.AppId, display.Id, spaceId, clamped);
        }
        return applied;
    }

    public bool SnapFrontWindow(SnapTarget target, bool showFeedback = false)
    {
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;
        var clamped = ctx.Value.Layout.ClampTarget(target);
        var ok = SnapWindow(ctx.Value.Window, clamped, ctx.Value.Layout, ctx.Value.Display, ctx.Value.SpaceId);
        if (ok && showFeedback)
        {
            _adapter.FlashSnapFeedback(ctx.Value.Display, ctx.Value.Layout, clamped);
        }
        return ok;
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
        if (ok && showFeedback) _adapter.FlashSnapFeedback(dstDisplay, dstLayout, dstTarget);
        return ok;
    }

    public bool UndoLastSnap(bool showFeedback = false)
    {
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
                _adapter.FlashToast(display, "Restored Window", string.IsNullOrEmpty(focused.Title) ? focused.AppId : focused.Title);
            }
        }
        return restored;
    }

    // Layout & settings mutations
    public void CycleNextLayout(bool showFeedback = false)
    {
        if (IsGridEditorOpen || _state.Layouts.Count == 0) return;
        var display = ResolveActiveDisplay();
        if (display is null) return;
        var ws = _adapter.GetActiveWorkspace(display.Id);
        var current = _state.ResolveLayoutForWorkspace(display.Id, ws?.Id);
        var idx = _state.Layouts.ToList().FindIndex(l => string.Equals(l.Id, current.Id, StringComparison.Ordinal));
        var next = _state.Layouts[(Math.Max(0, idx) + 1) % _state.Layouts.Count];

        SelectLayout(next.Id, display.Id, ws?.Id);
        if (showFeedback)
        {
            var label = ActiveWorkspaceDisplayName(display.Id);
            var prefix = !string.IsNullOrEmpty(label) ? $"{label} • " : "";
            var summary = next.IsMosaic
                ? $"Dynamic Mosaic • {next.SummaryLabel}"
                : $"{next.RowCount} rows × {next.ColumnCount} columns";
            _adapter.FlashToast(display, next.Name, $"{prefix}{summary}");
        }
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
                _adapter.FlashToast(
                    disp,
                    nextLocked ? "Grid Layout Locked" : "Grid Layout Unlocked",
                    nextLocked
                        ? "Dividers protected from accidental resize"
                        : "Linked window resizing resumed");
            }
        }
        return nextLocked;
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
    public bool BeginMoveDrag(ManagedWindowInfo window)
    {
        CancelDrag();
        if (!_state.Settings.EnableDragToSnap || IsAppExcluded(window.AppId)) return false;
        var initial = _adapter.GetWindowFrame(window.Id) ?? window.Frame;
        _moveDrag = new MoveDragSession { Window = window, InitialFrame = initial };
        return true;
    }

    public void UpdateMoveDrag(GridPoint pointer, ModifierState modifiers)
    {
        var session = _moveDrag;
        if (session is null || session.IsCancelled) return;

        var s = _state.Settings;
        if (!s.EnableDragToSnap || !DisplayHelpers.IsTriggerActive(s.DragTrigger, modifiers))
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

        var ws = _adapter.GetActiveWorkspace(display.Id);
        var layout = _state.ResolveLayoutForWorkspace(display.Id, ws?.Id);
        if (session.ActiveDisplay?.Id != display.Id)
        {
            session.SweepAnchorTarget = null;
        }

        var (sweepMod, sweepLabel) = ModifierLabels.ResolveSecondarySweepModifier(s.DragTrigger, s.SweepModifier);
        var isSweeping = DisplayHelpers.IsModifierPressed(sweepMod, modifiers);

        SnapTarget? resolved;
        if (isSweeping)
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
                s.DragTrigger,
                sweepLabel,
                ActiveWorkspaceDisplayName(display.Id),
                s.LockGridLayout));
        }
    }

    public bool EndMoveDrag(ModifierState modifiers)
    {
        var session = _moveDrag;
        _moveDrag = null;
        _adapter.HideOverlay();

        if (session is null || session.IsCancelled || !session.IsOverlayShowing) return false;
        var s = _state.Settings;
        if (!s.EnableDragToSnap || !DisplayHelpers.IsTriggerActive(s.DragTrigger, modifiers)) return false;
        if (session.ActiveDisplay is null || session.ActiveTarget is null) return false;

        var spaceId = _adapter.GetActiveWorkspace(session.ActiveDisplay.Id)?.Id;
        var layout = _state.ResolveLayoutForWorkspace(session.ActiveDisplay.Id, spaceId);
        return SnapWindow(session.Window, session.ActiveTarget, layout, session.ActiveDisplay, spaceId, session.InitialFrame);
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
        if (!s.EnableLinkedWindowResizing || s.LockGridLayout || IsAppExcluded(window.AppId) || ShouldSuppressLinkedResize(modifiers))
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

    private bool TransformFrontWindowTarget(
        bool showFeedback,
        Func<SnapTarget, GridLayout, GridRect, SnapTarget> transform)
    {
        var ctx = ResolveFocusedContext();
        if (ctx is null) return false;
        var current = FrameCalculator.NearestTarget(ctx.Value.Frame, ctx.Value.Layout, ctx.Value.Display.WorkArea);
        var next = transform(current, ctx.Value.Layout, ctx.Value.Display.WorkArea);
        var ok = SnapWindow(ctx.Value.Window, next, ctx.Value.Layout, ctx.Value.Display, ctx.Value.SpaceId);
        if (ok && showFeedback) _adapter.FlashSnapFeedback(ctx.Value.Display, ctx.Value.Layout, next);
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
            _snappedWindows[entry.WindowId] = entry with { SpaceId = spaceId ?? entry.SpaceId, Target = mapped };
        }
    }
}
