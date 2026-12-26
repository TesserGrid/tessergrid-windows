using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;

namespace TesserGrid.Core.Runtime;

public enum NewLayoutTemplate
{
    RegularTwoByFour,
    MosaicFocusAndStack,
    MosaicUltrawideBento,
    MosaicDashboard,
    MosaicSingleTile,
}

public static class NewLayoutTemplateExtensions
{
    public static readonly IReadOnlyList<NewLayoutTemplate> All =
    [
        NewLayoutTemplate.RegularTwoByFour,
        NewLayoutTemplate.MosaicFocusAndStack,
        NewLayoutTemplate.MosaicUltrawideBento,
        NewLayoutTemplate.MosaicDashboard,
        NewLayoutTemplate.MosaicSingleTile,
    ];

    public static string DisplayName(this NewLayoutTemplate t) => t switch
    {
        NewLayoutTemplate.RegularTwoByFour => "Regular Grid (2 × 4)",
        NewLayoutTemplate.MosaicFocusAndStack => "Focus + Stack",
        NewLayoutTemplate.MosaicUltrawideBento => "Ultrawide Bento",
        NewLayoutTemplate.MosaicDashboard => "Dashboard 1 + 3",
        NewLayoutTemplate.MosaicSingleTile => "Blank Single Tile",
        _ => "Custom Grid",
    };
}

public abstract record PendingUnsavedAction
{
    public sealed record SelectPreset(string LayoutId) : PendingUnsavedAction;
    public sealed record SelectDisplay(DisplayInfo Display) : PendingUnsavedAction;
    public sealed record CreateNewPreset(NewLayoutTemplate Template) : PendingUnsavedAction;
    public sealed record CancelEditor : PendingUnsavedAction;
}

public sealed record PendingActionSummary(
    string Title,
    string Message,
    string SaveButtonTitle,
    string DiscardButtonTitle);

public abstract record EditorDividerRef
{
    public sealed record Regular(TrackAxis Axis, int Index) : EditorDividerRef;
    public sealed record Mosaic(string SplitId) : EditorDividerRef;
}

public sealed class GridEditorSessionCallbacks
{
    public required Action<DisplayInfo> OnSelectDisplay { get; init; }
    public required Action<GridLayout, DisplayInfo> OnSaveAndApply { get; init; }
    public Action<GridLayout, DisplayInfo>? OnSaveLayoutOnly { get; init; }
    public required Action<GridLayout, DisplayInfo> OnCreateLayout { get; init; }
    public required Func<string, bool> OnDeleteLayout { get; init; }
    public required Func<IReadOnlyList<GridLayout>> OnResetAllLayouts { get; init; }
    public required Action OnCancel { get; init; }
}

/// <summary>
/// Platform-independent Interactive Grid Editor state machine matching tessergrid-macos v0.1.6:
/// - 50-step Undo/Redo with continuous drag/slider/rename coalescing
/// - Default & Custom grouping with automatic Default → Custom forking on save
/// - Keyboard divider focus cycling (Tab), 5%/1% nudging, and Delete removal
/// - Unsaved-edit guards on preset/monitor/template switch and close/cancel
/// - Top/Bottom toolbar anchor toggle and Reset All Grids
/// </summary>
public sealed class GridEditorSession
{
    public const int MaxUndoDepth = 50;

    public List<DisplayInfo> Displays { get; set; }
    public DisplayInfo TargetDisplay { get; private set; }
    public string? WorkspaceLabel { get; private set; }
    public List<GridLayout> AllLayouts { get; set; }
    public GridLayout DraftLayout { get; private set; }
    public GridLayout SavedBaselineLayout { get; private set; }
    public PendingUnsavedAction? PendingAction { get; private set; }
    public bool HudAtTop { get; private set; }
    public EditorDividerRef? FocusedDivider { get; set; }
    public EditorDividerRef? ActiveDivider { get; set; }
    public bool IsShiftSnapActive { get; private set; }

    private readonly List<GridLayout> _undoStack = [];
    private readonly List<GridLayout> _redoStack = [];
    private GridLayout? _pendingContinuousSnapshot;
    private readonly GridEditorSessionCallbacks _callbacks;

    public GridEditorSession(
        IReadOnlyList<DisplayInfo> displays,
        DisplayInfo targetDisplay,
        string? workspaceLabel,
        IReadOnlyList<GridLayout> allLayouts,
        GridLayout initialLayout,
        GridEditorSessionCallbacks callbacks)
    {
        Displays = displays.ToList();
        TargetDisplay = targetDisplay;
        WorkspaceLabel = workspaceLabel;
        AllLayouts = allLayouts.ToList();
        DraftLayout = initialLayout;
        SavedBaselineLayout = initialLayout;
        _callbacks = callbacks;
    }

    public IReadOnlyList<GridLayout> UndoStack => _undoStack;
    public IReadOnlyList<GridLayout> RedoStack => _redoStack;
    public bool HasUnsavedChanges => !GridLayout.LayoutsEqual(DraftLayout, SavedBaselineLayout);
    public bool WillForkDefaultOnSave => SavedBaselineLayout.IsDefault && HasUnsavedChanges;
    public bool CanUndo => _undoStack.Count > 0 || (_pendingContinuousSnapshot is not null && !GridLayout.LayoutsEqual(_pendingContinuousSnapshot, DraftLayout));
    public bool CanRedo => _redoStack.Count > 0;
    public List<GridLayout> DefaultLayouts => GridLayout.GetDefaultLayouts(AllLayouts);
    public List<GridLayout> CustomLayouts => GridLayout.GetCustomLayouts(AllLayouts);
    public bool CanDeleteCurrentLayout => AllLayouts.Count > 1 && AllLayouts.Any(l => l.Id == DraftLayout.Id);
    public bool IsDraggingAnyDivider => ActiveDivider is not null;

    public void ToggleHudPosition() => HudAtTop = !HudAtTop;

    public void LoadDisplay(DisplayInfo display, GridLayout layout, string? workspaceLabel)
    {
        TargetDisplay = display;
        WorkspaceLabel = workspaceLabel;
        DraftLayout = layout;
        SavedBaselineLayout = layout;
        PendingAction = null;
        ActiveDivider = null;
        FocusedDivider = null;
        IsShiftSnapActive = false;
        ClearHistory();
    }

    public void SyncExternalSelection(GridLayout layout, IReadOnlyList<GridLayout> allLayouts)
    {
        AllLayouts = allLayouts.ToList();
        DraftLayout = layout;
        SavedBaselineLayout = layout;
        PendingAction = null;
        ActiveDivider = null;
        FocusedDivider = null;
        IsShiftSnapActive = false;
        ClearHistory();
    }

    // Undo / Redo
    public void BeginContinuousEdit()
    {
        _pendingContinuousSnapshot ??= DraftLayout;
    }

    public void EndContinuousEdit()
    {
        if (_pendingContinuousSnapshot is null) return;
        var before = _pendingContinuousSnapshot;
        _pendingContinuousSnapshot = null;
        if (!GridLayout.LayoutsEqual(before, DraftLayout))
        {
            PushUndoSnapshot(before);
        }
    }

    public bool Undo()
    {
        if (_pendingContinuousSnapshot is not null)
        {
            var pending = _pendingContinuousSnapshot;
            _pendingContinuousSnapshot = null;
            if (!GridLayout.LayoutsEqual(pending, DraftLayout))
            {
                _redoStack.Add(DraftLayout);
                DraftLayout = pending;
                return true;
            }
        }
        if (_undoStack.Count == 0) return false;
        var prev = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _redoStack.Add(DraftLayout);
        DraftLayout = prev;
        return true;
    }

    public bool Redo()
    {
        _pendingContinuousSnapshot = null;
        if (_redoStack.Count == 0) return false;
        var next = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _undoStack.Add(DraftLayout);
        if (_undoStack.Count > MaxUndoDepth)
        {
            _undoStack.RemoveRange(0, _undoStack.Count - MaxUndoDepth);
        }
        DraftLayout = next;
        return true;
    }

    private bool RecordDiscreteEdit(Func<GridLayout, GridLayout?> mutator)
    {
        EndContinuousEdit();
        var before = DraftLayout;
        var after = mutator(before);
        if (after is null || GridLayout.LayoutsEqual(before, after)) return false;
        DraftLayout = after;
        PushUndoSnapshot(before);
        return true;
    }

    private void PushUndoSnapshot(GridLayout snapshot)
    {
        _undoStack.Add(snapshot);
        if (_undoStack.Count > MaxUndoDepth)
        {
            _undoStack.RemoveRange(0, _undoStack.Count - MaxUndoDepth);
        }
        _redoStack.Clear();
    }

    private void ClearHistory()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _pendingContinuousSnapshot = null;
    }

    // Keyboard divider navigation
    public List<EditorDividerRef> AllEditorDividers()
    {
        var list = new List<EditorDividerRef>();
        if (DraftLayout.MosaicRoot is not null)
        {
            foreach (var splitId in DraftLayout.MosaicRoot.GetSplitIds())
            {
                list.Add(new EditorDividerRef.Mosaic(splitId));
            }
            return list;
        }
        for (var i = 0; i < DraftLayout.ColumnDividers.Count; i++) list.Add(new EditorDividerRef.Regular(TrackAxis.Column, i));
        for (var i = 0; i < DraftLayout.RowDividers.Count; i++) list.Add(new EditorDividerRef.Regular(TrackAxis.Row, i));
        return list;
    }

    public EditorDividerRef? CycleFocusedDivider(int direction = 1)
    {
        var all = AllEditorDividers();
        if (all.Count == 0)
        {
            FocusedDivider = null;
            return null;
        }
        var curIdx = FocusedDivider is not null ? all.FindIndex(d => Equals(d, FocusedDivider)) : -1;
        var nextIdx = curIdx < 0
            ? (direction >= 0 ? 0 : all.Count - 1)
            : (curIdx + (direction >= 0 ? 1 : -1) + all.Count) % all.Count;
        FocusedDivider = all[nextIdx];
        return FocusedDivider;
    }

    public bool NudgeFocusedDivider(GridDirection direction, bool finePrecision = false)
    {
        var step = finePrecision ? 0.01 : 0.05;
        if (FocusedDivider is EditorDividerRef.Regular reg)
        {
            if (reg.Axis == TrackAxis.Column)
            {
                return direction switch
                {
                    GridDirection.Left => NudgeDivider(TrackAxis.Column, reg.Index, -step),
                    GridDirection.Right => NudgeDivider(TrackAxis.Column, reg.Index, step),
                    _ => false,
                };
            }
            return direction switch
            {
                GridDirection.Up => NudgeDivider(TrackAxis.Row, reg.Index, -step),
                GridDirection.Down => NudgeDivider(TrackAxis.Row, reg.Index, step),
                _ => false,
            };
        }
        if (FocusedDivider is EditorDividerRef.Mosaic mos && DraftLayout.MosaicRoot is not null)
        {
            var info = DraftLayout.MosaicRoot.FindSplitInfo(mos.SplitId);
            if (!info.HasValue) return false;
            var delta = info.Value.Axis == TrackAxis.Column
                ? direction switch { GridDirection.Left => -step, GridDirection.Right => step, _ => 0.0 }
                : direction switch { GridDirection.Up => -step, GridDirection.Down => step, _ => 0.0 };
            if (Math.Abs(delta) < 1e-9) return false;
            return RecordDiscreteEdit(l => l.MoveMosaicDivider(mos.SplitId, info.Value.Ratio + delta));
        }
        return false;
    }

    public bool RemoveFocusedDivider()
    {
        if (FocusedDivider is not EditorDividerRef.Regular reg) return false;
        if (!RemoveDivider(reg.Axis, reg.Index)) return false;
        var remaining = AllEditorDividers();
        FocusedDivider = remaining.FirstOrDefault();
        return true;
    }

    public bool IsCellAdjacentToActiveDivider(int row, int column) =>
        ActiveDivider is EditorDividerRef.Regular reg &&
        (reg.Axis == TrackAxis.Column
            ? column == reg.Index || column == reg.Index + 1
            : row == reg.Index || row == reg.Index + 1);

    public bool IsMosaicTileAdjacentToActiveDivider(string leafId) =>
        ActiveDivider is EditorDividerRef.Mosaic mos &&
        DraftLayout.MosaicRoot is not null &&
        DraftLayout.MosaicRoot.LeafIdsUnderSplit(mos.SplitId).Contains(leafId);

    // Unsaved-edit guards
    public void RequestSelectPreset(string layoutId)
    {
        if (string.Equals(layoutId, DraftLayout.Id, StringComparison.Ordinal)) return;
        if (HasUnsavedChanges) PendingAction = new PendingUnsavedAction.SelectPreset(layoutId);
        else SelectPreset(layoutId);
    }

    public void RequestSelectDisplay(DisplayInfo display)
    {
        if (string.Equals(display.Id, TargetDisplay.Id, StringComparison.Ordinal)) return;
        if (HasUnsavedChanges) PendingAction = new PendingUnsavedAction.SelectDisplay(display);
        else _callbacks.OnSelectDisplay(display);
    }

    public void RequestCreateNewPreset(NewLayoutTemplate template)
    {
        if (HasUnsavedChanges) PendingAction = new PendingUnsavedAction.CreateNewPreset(template);
        else CreateNewPreset(template);
    }

    public void RequestCancel()
    {
        if (HasUnsavedChanges) PendingAction = new PendingUnsavedAction.CancelEditor();
        else _callbacks.OnCancel();
    }

    public void ConfirmPendingAction(bool saveFirst)
    {
        var action = PendingAction;
        if (action is null) return;
        PendingAction = null;

        if (action is PendingUnsavedAction.CancelEditor)
        {
            if (saveFirst) SaveAndClose();
            else _callbacks.OnCancel();
            return;
        }

        if (saveFirst) SaveCurrentDraftInPlace();

        switch (action)
        {
            case PendingUnsavedAction.SelectPreset sp: SelectPreset(sp.LayoutId); break;
            case PendingUnsavedAction.SelectDisplay sd: _callbacks.OnSelectDisplay(sd.Display); break;
            case PendingUnsavedAction.CreateNewPreset cn: CreateNewPreset(cn.Template); break;
        }
    }

    public void CancelPendingAction() => PendingAction = null;

    public PendingActionSummary GetPendingActionSummary(PendingUnsavedAction action)
    {
        var trimmed = DraftLayout.Name.Trim();
        var title = string.IsNullOrEmpty(trimmed) ? "Unsaved Grid Changes" : $"Unsaved Changes to “{trimmed}”";
        return action switch
        {
            PendingUnsavedAction.SelectPreset sp => new(
                title,
                $"The current grid has unsaved edits. Save them before switching to “{AllLayouts.FirstOrDefault(l => l.Id == sp.LayoutId)?.Name ?? "the selected grid"}”, or discard your changes?",
                "Save & Switch",
                "Discard & Switch"),
            PendingUnsavedAction.SelectDisplay sd => new(
                title,
                $"The current grid has unsaved edits. Save them before switching to {DisplayHelpers.DisambiguatedDisplayName(sd.Display, Displays)}’s grid, or discard your changes?",
                "Save & Switch",
                "Discard & Switch"),
            PendingUnsavedAction.CreateNewPreset cn => new(
                title,
                $"The current grid has unsaved edits. Save them before creating a new “{cn.Template.DisplayName()}” grid, or discard your changes?",
                "Save & Create",
                "Discard & Create"),
            _ => new(
                title,
                "The current grid has unsaved edits. Save and apply them before closing, or discard your changes?",
                "Save & Close",
                "Discard & Close"),
        };
    }

    // Preset management
    public bool SelectPreset(string layoutId)
    {
        var found = AllLayouts.FirstOrDefault(l => string.Equals(l.Id, layoutId, StringComparison.Ordinal));
        if (found is null) return false;
        DraftLayout = found;
        SavedBaselineLayout = found;
        PendingAction = null;
        ActiveDivider = null;
        FocusedDivider = null;
        ClearHistory();
        return true;
    }

    public GridLayout CreateNewPreset(NewLayoutTemplate template)
    {
        var newLayout = template switch
        {
            NewLayoutTemplate.RegularTwoByFour => GridLayout.Uniform(UniqueName("Custom Grid"), 2, 4, DraftLayout.OuterMargin, DraftLayout.CellGap, isDefault: false),
            NewLayoutTemplate.MosaicFocusAndStack => GridLayout.Mosaic(UniqueName("Focus + Stack"), SplitNode.FocusAndStack(), DraftLayout.OuterMargin, DraftLayout.CellGap, isDefault: false),
            NewLayoutTemplate.MosaicUltrawideBento => GridLayout.Mosaic(UniqueName("Ultrawide Bento"), SplitNode.UltrawideBento(), DraftLayout.OuterMargin, DraftLayout.CellGap, isDefault: false),
            NewLayoutTemplate.MosaicDashboard => GridLayout.Mosaic(UniqueName("Dashboard 1 + 3"), SplitNode.DashboardOnePlusThree(), DraftLayout.OuterMargin, DraftLayout.CellGap, isDefault: false),
            _ => GridLayout.Mosaic(UniqueName("Custom Mosaic"), SplitNode.CreateLeaf(), DraftLayout.OuterMargin, DraftLayout.CellGap, isDefault: false),
        };

        AllLayouts.Add(newLayout);
        DraftLayout = newLayout;
        SavedBaselineLayout = newLayout;
        PendingAction = null;
        ClearHistory();
        _callbacks.OnCreateLayout(newLayout, TargetDisplay);
        return newLayout;
    }

    public GridLayout DuplicateCurrentPreset()
    {
        var copy = new GridLayout(
            null,
            UniqueName($"{DraftLayout.Name} Copy"),
            DraftLayout.ColumnDividers,
            DraftLayout.RowDividers,
            DraftLayout.OuterMargin,
            DraftLayout.CellGap,
            DraftLayout.MinTrackFraction,
            DraftLayout.MosaicRoot,
            isDefault: false);
        AllLayouts.Add(copy);
        DraftLayout = copy;
        SavedBaselineLayout = copy;
        PendingAction = null;
        ClearHistory();
        _callbacks.OnCreateLayout(copy, TargetDisplay);
        return copy;
    }

    public bool DeleteCurrentPreset()
    {
        if (!CanDeleteCurrentLayout) return false;
        var deletedId = DraftLayout.Id;
        if (!_callbacks.OnDeleteLayout(deletedId)) return false;

        AllLayouts.RemoveAll(l => l.Id == deletedId);
        if (AllLayouts.Count > 0)
        {
            DraftLayout = AllLayouts[0];
            SavedBaselineLayout = AllLayouts[0];
        }
        PendingAction = null;
        ClearHistory();
        return true;
    }

    public void ResetAllLayouts()
    {
        var fresh = _callbacks.OnResetAllLayouts();
        if (fresh.Count == 0) return;
        AllLayouts = fresh.ToList();
        DraftLayout = fresh[0];
        SavedBaselineLayout = fresh[0];
        PendingAction = null;
        ActiveDivider = null;
        FocusedDivider = null;
        ClearHistory();
    }

    // Grid editing
    public bool ConvertToDynamicMosaic() => RecordDiscreteEdit(l => l.ConvertedToMosaic());
    public bool AddTrack(TrackAxis axis) => RecordDiscreteEdit(l => l.AddTrack(axis));
    public bool RemoveTrack(TrackAxis axis) => RecordDiscreteEdit(l => l.RemoveTrack(axis));
    public bool RemoveDivider(TrackAxis axis, int index) => RecordDiscreteEdit(l => l.RemoveDivider(axis, index));
    public bool SplitMosaicTile(string leafId, TrackAxis axis) => RecordDiscreteEdit(l => l.SplitMosaicTile(leafId, axis));
    public bool RemoveMosaicTile(string leafId) => RecordDiscreteEdit(l => l.RemoveMosaicTile(leafId));
    public bool Equalize(TrackAxis? axis = null) => RecordDiscreteEdit(l => l.Equalize(axis));

    public bool DragDivider(TrackAxis axis, int index, double coordinate, GridRect container, double? snapStep = null)
    {
        BeginContinuousEdit();
        ActiveDivider = new EditorDividerRef.Regular(axis, index);
        FocusedDivider = ActiveDivider;
        IsShiftSnapActive = snapStep.HasValue && snapStep.Value > 0;
        var frac = FrameCalculator.NormalizedFraction(coordinate, axis, DraftLayout, container);
        var moved = DraftLayout.MoveDivider(axis, index, frac, snapStep);
        if (!moved.HasValue) return false;
        DraftLayout = moved.Value.Layout;
        return true;
    }

    public bool NudgeDivider(TrackAxis axis, int index, double delta) =>
        RecordDiscreteEdit(l =>
        {
            var divs = l.DividersForAxis(axis);
            if (index < 0 || index >= divs.Count) return null;
            return l.MoveDivider(axis, index, divs[index] + delta)?.Layout;
        });

    public bool DragMosaicDivider(ResolvedMosaicDivider divider, double coordinate, double? snapStep = null)
    {
        BeginContinuousEdit();
        ActiveDivider = new EditorDividerRef.Mosaic(divider.Id);
        FocusedDivider = ActiveDivider;
        IsShiftSnapActive = snapStep.HasValue && snapStep.Value > 0;
        var ratio = FrameCalculator.NormalizedMosaicRatio(coordinate, divider);
        var next = DraftLayout.MoveMosaicDivider(divider.Id, ratio, snapStep);
        if (next is null) return false;
        DraftLayout = next;
        return true;
    }

    public bool SetWindowGap(double gap, bool continuous = false)
    {
        if (!double.IsFinite(gap)) return false;
        var clamped = Math.Clamp(gap, 0, 48);
        if (continuous)
        {
            BeginContinuousEdit();
            if (Math.Abs(DraftLayout.CellGap - clamped) < 1e-9) return false;
            DraftLayout = DraftLayout with { CellGap = clamped };
            return true;
        }
        return RecordDiscreteEdit(l => Math.Abs(l.CellGap - clamped) < 1e-9 ? null : l with { CellGap = clamped });
    }

    public bool SetOuterMargin(double margin, bool continuous = false)
    {
        if (!double.IsFinite(margin)) return false;
        var clamped = Math.Clamp(margin, 0, 48);
        if (continuous)
        {
            BeginContinuousEdit();
            if (Math.Abs(DraftLayout.OuterMargin - clamped) < 1e-9) return false;
            DraftLayout = DraftLayout with { OuterMargin = clamped };
            return true;
        }
        return RecordDiscreteEdit(l => Math.Abs(l.OuterMargin - clamped) < 1e-9 ? null : l with { OuterMargin = clamped });
    }

    public bool SetName(string name, bool continuous = false)
    {
        if (continuous)
        {
            BeginContinuousEdit();
            if (DraftLayout.Name == name) return false;
            DraftLayout = DraftLayout with { Name = name };
            return true;
        }
        return RecordDiscreteEdit(l => l.Name == name ? null : l with { Name = name });
    }

    public void EndDividerDrag()
    {
        EndContinuousEdit();
        ActiveDivider = null;
        IsShiftSnapActive = false;
    }

    // Save & Default → Custom automatic forking
    public GridLayout SaveCurrentDraftInPlace()
    {
        EndContinuousEdit();
        var saved = PrepareLayoutForSave();
        ApplySavedLocally(saved);
        _callbacks.OnSaveLayoutOnly?.Invoke(saved, TargetDisplay);
        return saved;
    }

    public GridLayout SaveAndClose()
    {
        EndContinuousEdit();
        var saved = PrepareLayoutForSave();
        ApplySavedLocally(saved);
        _callbacks.OnSaveAndApply(saved, TargetDisplay);
        return saved;
    }

    private void ApplySavedLocally(GridLayout saved)
    {
        DraftLayout = saved;
        var idx = AllLayouts.FindIndex(l => l.Id == saved.Id);
        if (idx >= 0) AllLayouts[idx] = saved;
        else AllLayouts.Add(saved);
        SavedBaselineLayout = saved;
        ClearHistory();
    }

    private GridLayout PrepareLayoutForSave()
    {
        var trimmed = DraftLayout.Name.Trim();
        var name = string.IsNullOrEmpty(trimmed)
            ? (DraftLayout.IsMosaic ? "Custom Mosaic" : "Custom Grid")
            : trimmed;
        var sanitized = name == DraftLayout.Name ? DraftLayout : DraftLayout with { Name = name };

        if (SavedBaselineLayout.IsDefault && HasUnsavedChanges)
        {
            var customName = string.Equals(sanitized.Name, SavedBaselineLayout.Name, StringComparison.Ordinal)
                ? UniqueName($"{sanitized.Name} Custom")
                : sanitized.Name;
            return new GridLayout(
                null,
                customName,
                sanitized.ColumnDividers,
                sanitized.RowDividers,
                sanitized.OuterMargin,
                sanitized.CellGap,
                sanitized.MinTrackFraction,
                sanitized.MosaicRoot,
                isDefault: false);
        }
        return sanitized;
    }

    private string UniqueName(string baseName)
    {
        var existing = new HashSet<string>(AllLayouts.Select(l => l.Name), StringComparer.Ordinal);
        if (!existing.Contains(baseName)) return baseName;
        var suffix = 2;
        while (existing.Contains($"{baseName} {suffix}")) suffix++;
        return $"{baseName} {suffix}";
    }
}
