using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using TesserGrid.App.Editor;
using TesserGrid.App.Native;
using TesserGrid.App.Overlay;
using TesserGrid.App.Settings;
using TesserGrid.App.Tray;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using TesserGrid.Core.Persistence;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.State;

internal enum SettingsTab
{
    General,
    Shortcuts,
    GridAndSpacing,
    Workspaces,
    AppRules,
    ExcludedApps,
    About,
}

internal sealed class AppController : IPlatformAdapter, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly FilePresetStore _store;
    private readonly DisplayManager _displayManager;
    private readonly VirtualDesktopManager _virtualDesktopManager;
    private readonly WindowManager _windowManager;
    private readonly HotkeyManager _hotkeyManager;
    private readonly DragMonitor _dragMonitor;
    private readonly OverlayWindow _overlayWindow;
    private readonly TrayIconController _trayIcon;
    private readonly UpdateChecker _updateChecker;

    private GridEditorWindow? _editorWindow;
    private SettingsWindow? _settingsWindow;
    private UpdateProgressWindow? _updateProgressWindow;
    private int _deferNotifyDepth;
    private bool _disposed;

    public TesserGridController Core { get; }
    internal Dispatcher Dispatcher => _dispatcher;
    public UpdateChecker UpdateChecker => _updateChecker;
    public IReadOnlySet<ShortcutAction> FailedShortcutActions => _hotkeyManager.FailedActions;
    public IReadOnlySet<string> FailedWorkspaceShortcutIds => _hotkeyManager.FailedWorkspaceIds;
    public IReadOnlySet<string> FailedWorkspaceMoveShortcutIds => _hotkeyManager.FailedWorkspaceMoveIds;
    public IReadOnlySet<string> FailedSpaceShortcutIds => _hotkeyManager.FailedSpaceIds;
    public IReadOnlySet<string> FailedSpaceMoveShortcutIds => _hotkeyManager.FailedSpaceMoveIds;

    public event Action? StateChanged;

    public AppController(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _store = new FilePresetStore();
        _displayManager = new DisplayManager();
        _virtualDesktopManager = new VirtualDesktopManager();
        _windowManager = new WindowManager();
        _updateChecker = new UpdateChecker();

        var initialState = LoadInitialStateSafe();
        Core = new TesserGridController(initialState, this);

        _overlayWindow = new OverlayWindow();
        _hotkeyManager = new HotkeyManager();
        _hotkeyManager.ShortcutTriggered += OnShortcutTriggered;
        _hotkeyManager.WorkspaceShortcutTriggered += OnWorkspaceShortcutTriggered;
        _hotkeyManager.WorkspaceMoveShortcutTriggered += OnWorkspaceMoveShortcutTriggered;
        _hotkeyManager.SpaceShortcutTriggered += OnSpaceShortcutTriggered;
        _hotkeyManager.SpaceMoveShortcutTriggered += OnSpaceMoveShortcutTriggered;
        RegisterAllHotkeys();

        _dragMonitor = new DragMonitor(Core, _windowManager, _dispatcher);
        _dragMonitor.StateChanged += NotifyStateChanged;
        _dragMonitor.Start();
        Core.ResetAutomaticTilingMembership();

        _trayIcon = new TrayIconController(this);

        if (Core.State.Settings.CheckForUpdatesAutomatically)
        {
            _ = _updateChecker.CheckAutomaticallyIfDueAsync(true);
        }
    }

    public WorkspaceState State => Core.State;
    public bool HasUnsavedGridEditorChanges => _editorWindow?.HasUnsavedChanges == true;
    public string? UnsavedGridEditorLayoutName => _editorWindow?.DraftLayoutName;

    public IReadOnlyList<DisplayInfo> GetDisplays() => _displayManager.GetDisplays();

    public WorkspaceInfo? GetActiveWorkspace(string? displayId = null) =>
        _virtualDesktopManager.GetActiveWorkspace();

    public IReadOnlyList<WorkspaceInfo> GetWorkspaces(string? displayId = null) =>
        _virtualDesktopManager.GetWorkspaces();

    public ManagedWindowInfo? GetFocusedWindow() => _windowManager.GetFocusedWindow();

    public IReadOnlyList<ManagedWindowInfo> GetVisibleWindows(string displayId)
    {
        var display = GetDisplays().FirstOrDefault(d => string.Equals(d.Id, displayId, StringComparison.Ordinal));
        return display is not null ? _windowManager.GetVisibleWindowsOnDisplay(display) : [];
    }

    public IReadOnlyList<ManagedWindowInfo> GetAutomaticTilingCandidates() =>
        _windowManager.GetAutomaticTilingCandidates();

    public GridRect? GetWindowFrame(string windowId) => _windowManager.GetWindowFrame(windowId);

    public bool SetWindowFrame(string windowId, GridRect frame, GridRect? constrainBounds = null) =>
        _windowManager.SetWindowFrame(windowId, frame, constrainBounds);

    public Task<bool> FocusWindowAsync(string windowId, CancellationToken cancellationToken = default) =>
        _windowManager.FocusWindowAsync(windowId, cancellationToken);

    public bool SwitchToWorkspace(string spaceId) =>
        _virtualDesktopManager.SwitchToWorkspace(spaceId);

    public bool MoveWindowToWorkspace(string windowId, string spaceId, bool follow) =>
        WindowManager.TryParseWindowId(windowId, out var hwnd) &&
        _virtualDesktopManager.MoveWindowToWorkspace(hwnd, spaceId, follow);

    public void ApplyWorkspaceAppVisibility(
        IReadOnlySet<string> assignedAppIds,
        bool hideOtherApps,
        IReadOnlySet<string> excludedAppIds) =>
        _windowManager.ApplyWorkspaceAppVisibility(assignedAppIds, hideOtherApps, excludedAppIds);

    public IReadOnlyList<RunningAppInfo> GetRunningExternalApps() =>
        _windowManager.GetRunningExternalApps();

    public void PersistState(WorkspaceState state)
    {
        try
        {
            _store.Save(state);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TesserGrid] Failed to persist state: {ex.Message}");
        }
        if (_deferNotifyDepth == 0)
        {
            NotifyStateChanged();
        }
    }

    private void RunBatchMutation(Action mutation, bool reRegisterHotkeys = false)
    {
        _deferNotifyDepth++;
        try
        {
            mutation();
            if (reRegisterHotkeys)
            {
                RegisterAllHotkeys();
            }
        }
        finally
        {
            _deferNotifyDepth--;
        }
        if (_deferNotifyDepth == 0)
        {
            NotifyStateChanged();
        }
    }

    public void ShowDragOverlay(OverlayState overlay)
    {
        _overlayWindow.ShowDragOverlay(overlay);
    }

    public void HideOverlay()
    {
        _overlayWindow.HideOverlay();
    }

    public void ShowQuickSnapOverlay(QuickSnapOverlayState overlay)
    {
        _overlayWindow.ShowQuickSnapOverlay(
            overlay,
            target =>
            {
                Core.CommitQuickSnapTarget(target, showFeedback: true);
                NotifyStateChanged();
            },
            () => Core.DismissQuickSnapOverlay());
    }

    public void HideQuickSnapOverlay()
    {
        _overlayWindow.HideQuickSnapOverlay();
    }

    public void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target)
    {
        _overlayWindow.FlashSnapFeedback(display, layout, target);
    }

    public void FlashToast(DisplayInfo display, string title, string subtitle)
    {
        _overlayWindow.FlashToast(display, title, subtitle);
    }

    public void ToggleGridEditor(DisplayInfo display, string? spaceId)
    {
        if (_editorWindow is not null)
        {
            _editorWindow.RequestClose();
            return;
        }
        OpenGridEditor(display, spaceId);
    }

    public void OpenGridEditor(DisplayInfo? targetDisplay = null, string? spaceId = null)
    {
        var displays = GetDisplays();
        var display = targetDisplay ?? Core.ResolveActiveDisplay() ?? DisplayHelpers.PrimaryDisplay(displays);
        if (display is null) return;

        var ws = GetActiveWorkspace(display.Id);
        var resolvedSpaceId = spaceId ?? ws?.Id;
        var matchedWs = string.IsNullOrWhiteSpace(spaceId)
            ? ws
            : GetWorkspaces(display.Id).FirstOrDefault(w => string.Equals(w.Id, spaceId, StringComparison.Ordinal)) ?? ws;
        var wsLabel = matchedWs is not null
            ? Core.DisplayNameForWorkspace(matchedWs)
            : (!string.IsNullOrWhiteSpace(resolvedSpaceId) ? Core.State.CustomNameForSpace(resolvedSpaceId) : null);

        if (_editorWindow is not null)
        {
            _editorWindow.SwitchToDisplay(display, resolvedSpaceId, wsLabel);
            _editorWindow.Activate();
            return;
        }

        Core.CancelDrag();
        Core.SetGridEditorOpen(true);

        _editorWindow = new GridEditorWindow(this, displays, display, resolvedSpaceId, wsLabel);
        _editorWindow.Closed += (_, _) =>
        {
            _editorWindow = null;
            Core.SetGridEditorOpen(false);
            NotifyStateChanged();
        };
        _editorWindow.Show();
        _editorWindow.Activate();
        NotifyStateChanged();
    }

    public void OpenSettings(SettingsTab tab = SettingsTab.General)
    {
        Core.DismissQuickSnapOverlay();
        if (_settingsWindow is not null)
        {
            _settingsWindow.SelectTab(tab);
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(this, tab);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            _hotkeyManager.SetPaused(false);
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void SetHotkeysPaused(bool paused) => _hotkeyManager.SetPaused(paused);

    public void UpdateSettings(Func<AppSettings, AppSettings> updater)
    {
        var prev = Core.State.Settings;
        var next = updater(prev);
        if (Equals(prev, next)) return;

        if (prev.LaunchAtLogin != next.LaunchAtLogin)
        {
            StartupManager.SetLaunchAtLogin(next.LaunchAtLogin);
        }

        var shortcutsChanged = prev.Shortcuts.Count != next.Shortcuts.Count ||
                               prev.Shortcuts.Any(kv => !next.Shortcuts.TryGetValue(kv.Key, out var b) || !ShortcutBinding.BindingsEqual(kv.Value, b));
        RunBatchMutation(
            () => Core.ReplaceState(Core.State with { Settings = next }, persist: true),
            reRegisterHotkeys: shortcutsChanged);
    }

    public void SetShortcut(ShortcutAction action, ShortcutBinding? binding)
    {
        RunBatchMutation(() => Core.SetShortcut(action, binding), reRegisterHotkeys: true);
    }

    public void ResetShortcutsToDefaults()
    {
        RunBatchMutation(() =>
        {
            var defaults = ShortcutCatalog.DefaultWindowsShortcuts();
            var next = Core.State with
            {
                Settings = Core.State.Settings with
                {
                    Shortcuts = defaults,
                    ClearedShortcutActions = new HashSet<ShortcutAction>(),
                },
            };
            foreach (var (action, binding) in defaults)
            {
                next = next.RemoveDuplicateShortcuts(binding, excludingAction: action);
            }
            Core.ReplaceState(next, persist: true);
        }, reRegisterHotkeys: true);
    }

    public void ResetAllSettingsToDefaults()
    {
        StartupManager.SetLaunchAtLogin(false);
        RunBatchMutation(() => Core.ResetAllSettingsToDefaults(), reRegisterHotkeys: true);
    }

    // Hybrid App Workspaces & Desktop Names / Shortcuts
    public string? ActiveWorkspaceDisplayName(string? displayId = null) =>
        Core.ActiveWorkspaceDisplayName(displayId);

    public string? MenuBarWorkspaceLabel() =>
        Core.MenuBarWorkspaceLabel();

    public bool SetCustomSpaceName(string spaceId, string? name)
    {
        return Core.SetCustomSpaceName(spaceId, name);
    }

    public void SetSpaceShortcut(string spaceId, ShortcutBinding? binding)
    {
        RunBatchMutation(() => Core.SetSpaceShortcut(spaceId, binding), reRegisterHotkeys: true);
    }

    public void SetSpaceMoveShortcut(string spaceId, ShortcutBinding? binding)
    {
        RunBatchMutation(() => Core.SetSpaceMoveShortcut(spaceId, binding), reRegisterHotkeys: true);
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
        LogicalWorkspace created = null!;
        RunBatchMutation(() =>
        {
            created = Core.CreateLogicalWorkspace(
                name,
                symbolName,
                layoutId,
                assignedAppIdentifiers,
                hideOtherApps,
                shortcut,
                moveWindowShortcut);
        }, reRegisterHotkeys: shortcut is not null || moveWindowShortcut is not null);
        return created;
    }

    public void UpdateLogicalWorkspace(LogicalWorkspace workspace)
    {
        var prev = Core.State.LogicalWorkspaces.FirstOrDefault(w => string.Equals(w.Id, workspace.Id, StringComparison.Ordinal));
        var shortcutChanged = prev is null ||
                              !ShortcutBinding.BindingsEqual(prev.Shortcut, workspace.Shortcut) ||
                              !ShortcutBinding.BindingsEqual(prev.MoveWindowShortcut, workspace.MoveWindowShortcut);
        RunBatchMutation(() => Core.UpdateLogicalWorkspace(workspace), reRegisterHotkeys: shortcutChanged);
    }

    public void SetLogicalWorkspaceShortcut(string workspaceId, ShortcutBinding? binding)
    {
        RunBatchMutation(() => Core.SetLogicalWorkspaceShortcut(workspaceId, binding), reRegisterHotkeys: true);
    }

    public void SetLogicalWorkspaceMoveShortcut(string workspaceId, ShortcutBinding? binding)
    {
        RunBatchMutation(() => Core.SetLogicalWorkspaceMoveShortcut(workspaceId, binding), reRegisterHotkeys: true);
    }

    public WindowRule CreateWindowRule(
        string appIdentifier,
        string? windowTitleContains = null,
        int tileIndex = 1,
        string? layoutId = null,
        string? displayId = null,
        bool isEnabled = true)
    {
        WindowRule created = null!;
        RunBatchMutation(() =>
        {
            created = Core.CreateWindowRule(appIdentifier, windowTitleContains, tileIndex, layoutId, displayId, isEnabled);
        });
        return created;
    }

    public void UpdateWindowRule(WindowRule rule) => RunBatchMutation(() => Core.UpdateWindowRule(rule));

    public void DeleteWindowRule(string ruleId) => RunBatchMutation(() => Core.DeleteWindowRule(ruleId));

    public void DeleteLogicalWorkspace(string workspaceId)
    {
        var deleted = false;
        _deferNotifyDepth++;
        try
        {
            deleted = Core.DeleteLogicalWorkspace(workspaceId);
            if (deleted)
            {
                RegisterAllHotkeys();
            }
        }
        finally
        {
            _deferNotifyDepth--;
        }
        if (deleted && _deferNotifyDepth == 0)
        {
            NotifyStateChanged();
        }
    }

    public void ClearActiveLogicalWorkspace()
    {
        Core.ClearActiveLogicalWorkspace();
    }

    public void ActivateLogicalWorkspace(string workspaceId, bool showFeedback = true)
    {
        RunBatchMutation(() => Core.ActivateLogicalWorkspace(workspaceId, showFeedback));
    }

    public void SwitchToDesktopWorkspace(string spaceId, bool showFeedback = true)
    {
        RunBatchMutation(() => Core.SwitchToDesktopWorkspace(spaceId, showFeedback));
    }

    private void RegisterAllHotkeys()
    {
        var wsBindings = new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        var wsMoveBindings = new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        foreach (var ws in Core.State.LogicalWorkspaces)
        {
            if (ws.Shortcut is not null) wsBindings[ws.Id] = ws.Shortcut;
            if (ws.MoveWindowShortcut is not null) wsMoveBindings[ws.Id] = ws.MoveWindowShortcut;
        }
        _hotkeyManager.ApplyBindings(
            Core.State.Settings.Shortcuts,
            wsBindings,
            Core.State.SpaceShortcuts,
            wsMoveBindings,
            Core.State.SpaceMoveShortcuts);
    }

    public IReadOnlyList<GridLayout> ResetAllLayoutsToDefaults()
    {
        var fresh = Core.ResetAllLayoutsToDefaults();
        if (_editorWindow is not null && fresh.Count > 0)
        {
            _editorWindow.SyncExternalSelection(fresh[0], fresh);
        }
        NotifyStateChanged();
        return fresh;
    }

    public bool SelectLayoutWithEditorGuard(string layoutId, string? displayId = null, string? spaceId = null, Window? dialogOwner = null)
    {
        if (_editorWindow is not null && _editorWindow.HasUnsavedChanges)
        {
            var draftName = _editorWindow.DraftLayoutName;
            var msg = string.IsNullOrWhiteSpace(draftName)
                ? "The Grid Layout Editor has unsaved edits. Save them before switching layouts, or discard them?"
                : $"The Grid Layout Editor has unsaved edits to “{draftName}”. Save them before switching layouts, or discard them?";
            var result = dialogOwner is not null
                ? MessageBox.Show(dialogOwner, msg, "Unsaved Grid Changes", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning)
                : MessageBox.Show(msg, "Unsaved Grid Changes", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);

            if (result == MessageBoxResult.Cancel) return false;
            if (result == MessageBoxResult.Yes) _editorWindow.SaveDraftInPlace();
        }

        var ok = Core.SelectLayout(layoutId, displayId, spaceId);
        if (ok && _editorWindow is not null)
        {
            var dispId = displayId ?? _editorWindow.TargetDisplayId;
            var resolved = Core.State.ResolveLayoutForWorkspace(dispId, spaceId);
            _editorWindow.SyncExternalSelection(resolved, Core.State.Layouts);
        }
        NotifyStateChanged();
        return ok;
    }

    public void ClearUnusedWorkspaceOverrides()
    {
        var known = new HashSet<string>(GetWorkspaces().Select(w => w.Id), StringComparer.Ordinal);
        var prevSpaceShortcutCount = Core.State.SpaceShortcuts.Count + Core.State.SpaceMoveShortcuts.Count;
        var (next, removed) = Core.State.PruneWorkspaceAssignments(known);
        if (removed > 0)
        {
            RunBatchMutation(
                () => Core.ReplaceState(next, persist: true),
                reRegisterHotkeys: next.SpaceShortcuts.Count + next.SpaceMoveShortcuts.Count != prevSpaceShortcutCount);
        }
    }

    public void ExportLayoutsToFile(string path)
    {
        var json = PresetSerializer.ExportLayoutsJson(Core.State.Layouts);
        File.WriteAllText(path, json);
    }

    public int ImportLayoutsFromFile(string path)
    {
        var json = File.ReadAllText(path);
        var imported = PresetSerializer.ImportLayoutsJson(json);
        var (merged, processed) = Core.State.MergeImportedLayouts(imported);
        Core.ReplaceState(merged, persist: true);
        return processed;
    }

    public async Task CheckForUpdatesInteractiveAsync(bool showDialogWhenUpToDate)
    {
        if (_disposed) return;
        var result = await _updateChecker.CheckForUpdatesAsync();
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        try
        {
            await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed) return;
                switch (result)
                {
                    case UpdateCheckState.Available avail when avail.CanInstallDirectly && UpdateChecker.CanInstallInPlace:
                        var installAnswer = MessageBox.Show(
                            $"TesserGrid {avail.TagName} is available (you are running v{UpdateChecker.CurrentVersionString}).\n\nClick Yes to Install & Relaunch automatically, No to open GitHub Releases, or Cancel for later.",
                            "Update Available",
                            MessageBoxButton.YesNoCancel,
                            MessageBoxImage.Information);
                        if (installAnswer == MessageBoxResult.Yes)
                        {
                            _ = InstallAvailableUpdateAsync(avail, showErrorDialog: true);
                        }
                        else if (installAnswer == MessageBoxResult.No)
                        {
                            OpenUrl(avail.ReleaseUrl);
                        }
                        break;
                    case UpdateCheckState.Available avail:
                        var answer = MessageBox.Show(
                            $"TesserGrid {avail.TagName} is available (you are running v{UpdateChecker.CurrentVersionString}).\n\nOpen the GitHub Releases page to download it?",
                            "Update Available",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Information);
                        if (answer == MessageBoxResult.Yes)
                        {
                            OpenUrl(avail.ReleaseUrl);
                        }
                        break;
                    case UpdateCheckState.UpToDate upToDate when showDialogWhenUpToDate:
                        MessageBox.Show(
                            $"You’re up to date! TesserGrid v{upToDate.CurrentVersion} is the latest version.",
                            "TesserGrid Updates",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                        break;
                    case UpdateCheckState.Failed failed when showDialogWhenUpToDate:
                        MessageBox.Show(
                            failed.Message,
                            "Update Check Failed",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        break;
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Dispatcher shutting down
        }
    }

    public async Task InstallAvailableUpdateAsync(
        UpdateCheckState.Available? release = null,
        bool showErrorDialog = true)
    {
        if (_disposed) return;
        var target = release ?? _updateChecker.AvailableRelease;
        if (target is null || _updateChecker.IsBusy) return;

        using var installCts = new CancellationTokenSource();
        try
        {
            if (_disposed || _dispatcher.HasShutdownStarted) return;
            await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed) return;
                if (_updateProgressWindow is not null)
                {
                    _updateProgressWindow.Activate();
                    return;
                }
                _updateProgressWindow = new UpdateProgressWindow(_updateChecker, target.TagName, () => installCts.Cancel());
                _updateProgressWindow.Closed += (_, _) => _updateProgressWindow = null;
                _updateProgressWindow.Show();
                _updateProgressWindow.Activate();
            });

            var ok = await _updateChecker.InstallUpdateAsync(target, installCts.Token);
            if (_disposed || _dispatcher.HasShutdownStarted) return;

            await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed) return;
                if (ok)
                {
                    _updateProgressWindow?.AllowCloseAndClose();
                    QuitApplication();
                    return;
                }

                _updateProgressWindow?.AllowCloseAndClose();
                if (installCts.IsCancellationRequested)
                {
                    return;
                }
                if (showErrorDialog)
                {
                    var message = _updateChecker.State is UpdateCheckState.Failed f
                        ? f.Message
                        : "Could not install update.";
                    var openPage = MessageBox.Show(
                        $"{message}\n\nOpen the GitHub Releases page to download manually?",
                        "Could Not Install Update",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);
                    if (openPage == MessageBoxResult.Yes)
                    {
                        OpenUrl(target.ReleaseUrl);
                    }
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Cancelled or dispatcher shutting down
        }
    }

    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell open errors
        }
    }

    public void QuitApplication()
    {
        Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    private void OnShortcutTriggered(ShortcutAction action)
    {
        Core.HandleShortcutAction(action);
        NotifyStateChanged();
    }

    private void OnWorkspaceShortcutTriggered(string workspaceId)
    {
        if (Core.IsPaused) return;
        Core.ActivateLogicalWorkspace(workspaceId, showFeedback: true);
        NotifyStateChanged();
    }

    private void OnWorkspaceMoveShortcutTriggered(string workspaceId)
    {
        Core.SendFrontWindowAppToLogicalWorkspace(workspaceId, showFeedback: true);
        NotifyStateChanged();
    }

    private void OnSpaceShortcutTriggered(string spaceId)
    {
        if (Core.IsPaused) return;
        Core.SwitchToDesktopWorkspace(spaceId, showFeedback: true);
        NotifyStateChanged();
    }

    private void OnSpaceMoveShortcutTriggered(string spaceId)
    {
        Core.MoveFrontWindowToDesktop(spaceId, showFeedback: true);
        NotifyStateChanged();
    }

    private WorkspaceState LoadInitialStateSafe()
    {
        try
        {
            var loaded = _store.Load();
            // Sync LaunchAtLogin registry state if needed
            var regEnabled = StartupManager.IsLaunchAtLoginEnabled();
            if (loaded.Settings.LaunchAtLogin != regEnabled)
            {
                loaded = loaded with { Settings = loaded.Settings with { LaunchAtLogin = regEnabled } };
            }
            return loaded;
        }
        catch
        {
            _store.BackupCorruptFile();
            var fresh = WorkspaceState.InitialDefault();
            try { _store.Save(fresh); } catch { /* ignore */ }
            return fresh;
        }
    }

    private void NotifyStateChanged()
    {
        _dragMonitor?.SyncAutomaticTilingHooks();
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _dragMonitor.Dispose();
        _hotkeyManager.Dispose();
        _trayIcon.Dispose();
        _editorWindow?.ForceCloseWithoutPrompt();
        _updateProgressWindow?.AllowCloseAndClose();
        _settingsWindow?.Close();
        _overlayWindow.Close();
    }
}
