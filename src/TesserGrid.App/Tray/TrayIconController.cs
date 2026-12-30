using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;
using TesserGrid.App.Native;
using TesserGrid.App.State;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Localization;
using TesserGrid.Core.Models;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.Tray;

internal sealed class TrayIconController : IDisposable
{
    private readonly AppController _app;
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly Drawing.Icon _appIcon;
    private string _lastTooltipText = "TesserGrid";
    private bool _disposed;

    public TrayIconController(AppController app)
    {
        _app = app;
        _appIcon = LoadEmbeddedIcon();
        _menu = new WinForms.ContextMenuStrip();
        _menu.Opening += (_, _) => RebuildMenu();

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _appIcon,
            Text = "TesserGrid",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _notifyIcon.DoubleClick += (_, _) => _app.OpenGridEditor();
        _app.StateChanged += OnAppStateChanged;
        UpdateTrayTooltip();
    }

    private void OnAppStateChanged() => UpdateTrayTooltip();

    private void UpdateTrayTooltip(WorkspaceInfo? knownActiveWorkspace = null)
    {
        if (_disposed) return;
        if (!_app.Dispatcher.CheckAccess())
        {
            if (!_app.Dispatcher.HasShutdownStarted)
            {
                _app.Dispatcher.BeginInvoke(() => UpdateTrayTooltip(knownActiveWorkspace));
            }
            return;
        }

        string text = "TesserGrid";
        if (_app.State.Settings.IsPaused)
        {
            text = $"TesserGrid — {TesserGridStrings.T("TesserGrid Paused")}";
        }
        else if (_app.State.Settings.ShowWorkspaceNameInMenuBar)
        {
            string? label;
            var activeLogical = _app.Core.ActiveLogicalWorkspace;
            if (activeLogical is not null)
            {
                label = activeLogical.DisplayName;
            }
            else if (knownActiveWorkspace is not null)
            {
                label = _app.Core.DisplayNameForWorkspace(knownActiveWorkspace);
            }
            else
            {
                var ws = _app.GetActiveWorkspace();
                label = ws is not null ? _app.Core.DisplayNameForWorkspace(ws) : null;
            }
            if (!string.IsNullOrWhiteSpace(label))
            {
                text = $"TesserGrid — {label}";
            }
        }
        // WinForms NotifyIcon.Text enforces a 63-character maximum
        if (text.Length > 63)
        {
            text = text[..62] + "…";
        }
        if (!string.Equals(text, _lastTooltipText, StringComparison.Ordinal))
        {
            _lastTooltipText = text;
            _notifyIcon.Text = text;
        }
    }

    private static void DisposeToolStripItems(WinForms.ToolStripItemCollection items)
    {
        var snapshot = new WinForms.ToolStripItem[items.Count];
        items.CopyTo(snapshot, 0);
        items.Clear();
        foreach (var item in snapshot)
        {
            if (item is WinForms.ToolStripDropDownItem dropDown && dropDown.HasDropDownItems)
            {
                DisposeToolStripItems(dropDown.DropDownItems);
            }
            item.Dispose();
        }
    }

    private void RebuildMenu()
    {
        DisposeToolStripItems(_menu.Items);

        var displays = _app.GetDisplays();
        var activeDisplay = _app.Core.ResolveActiveDisplay() ?? DisplayHelpers.PrimaryDisplay(displays);
        var activeDisplayId = activeDisplay?.Id ?? "primary";
        var activeWorkspace = _app.GetActiveWorkspace(activeDisplayId);
        var activeSpaceId = activeWorkspace?.Id;
        var activeLayout = _app.State.ResolveLayoutForWorkspace(activeDisplayId, activeSpaceId);
        var settings = _app.State.Settings;
        var logicalWorkspaces = _app.Core.LogicalWorkspaces;
        var activeLogical = _app.Core.ActiveLogicalWorkspace;
        var customDesktopName = activeWorkspace is not null
            ? _app.Core.DisplayNameForWorkspace(activeWorkspace)
            : "Current Desktop";
        var activeWorkspaceLabel = activeLogical is not null
            ? activeLogical.DisplayName
            : (activeWorkspace is not null ? customDesktopName : null);

        UpdateTrayTooltip(activeWorkspace);

        // Workspaces switcher submenu (when App Workspaces exist)
        if (logicalWorkspaces.Count > 0)
        {
            var wsMenuTitle = activeLogical is not null
                ? $"Workspace: {activeLogical.DisplayName}"
                : "Workspaces";
            var wsMenu = new WinForms.ToolStripMenuItem(wsMenuTitle);
            foreach (var workspace in logicalWorkspaces)
            {
                var isActive = activeLogical is not null &&
                               string.Equals(activeLogical.Id, workspace.Id, StringComparison.Ordinal);
                var shortcutSuffix = workspace.Shortcut is not null
                    ? $"  {workspace.Shortcut.FormatDisplay()}"
                    : "";
                var item = new WinForms.ToolStripMenuItem($"{workspace.DisplayName}{shortcutSuffix}")
                {
                    Checked = isActive,
                };
                var capturedId = workspace.Id;
                item.Click += (_, _) => _app.ActivateLogicalWorkspace(capturedId, showFeedback: true);
                wsMenu.DropDownItems.Add(item);
            }

            if (activeLogical is not null)
            {
                wsMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
                var clearActiveItem = new WinForms.ToolStripMenuItem("Clear Active App Workspace");
                clearActiveItem.Click += (_, _) => _app.ClearActiveLogicalWorkspace();
                wsMenu.DropDownItems.Add(clearActiveItem);
            }

            wsMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
            var manageWsItem = new WinForms.ToolStripMenuItem("Manage Workspaces…");
            manageWsItem.Click += (_, _) => _app.OpenSettings(SettingsTab.Workspaces);
            wsMenu.DropDownItems.Add(manageWsItem);

            _menu.Items.Add(wsMenu);
            _menu.Items.Add(new WinForms.ToolStripSeparator());
        }

        // Status header
        var wsPrefix = !string.IsNullOrWhiteSpace(activeWorkspaceLabel) ? $"{activeWorkspaceLabel} • " : "";
        var lockTag = settings.LockGridLayout ? " 🔒" : "";
        var header = new WinForms.ToolStripMenuItem($"{wsPrefix}{activeLayout.Name} ({activeLayout.SummaryLabel}){lockTag}")
        {
            Enabled = false,
        };
        _menu.Items.Add(header);
        _menu.Items.Add(new WinForms.ToolStripSeparator());

        // Edit Grid Layout + Quick Actions
        var editItem = new WinForms.ToolStripMenuItem("Edit Grid Layout…");
        editItem.Click += (_, _) => _app.OpenGridEditor(activeDisplay, activeSpaceId);
        _menu.Items.Add(editItem);

        var quickSnapItem = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Quick Snap Overlay"))
        {
            Enabled = !settings.IsPaused,
        };
        quickSnapItem.Click += (_, _) => _app.Core.ToggleQuickSnapOverlay();
        _menu.Items.Add(quickSnapItem);

        var tileAllItem = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Tile All Open Windows"))
        {
            Enabled = !settings.IsPaused,
        };
        tileAllItem.Click += (_, _) => _app.Core.TileAllOpenWindows(showFeedback: true);
        _menu.Items.Add(tileAllItem);

        var tileDwindleItem = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Tile Windows with Dwindle"))
        {
            Enabled = !settings.IsPaused,
        };
        tileDwindleItem.Click += (_, _) => _app.Core.TileAllOpenWindows(showFeedback: true, dwindle: true);
        _menu.Items.Add(tileDwindleItem);

        var focusMenu = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Focus Window"))
        {
            Enabled = !settings.IsPaused,
        };
        AddDirItem(focusMenu, TesserGridStrings.T("Focus Left"), () => _ = _app.Core.FocusNeighborAsync(GridDirection.Left));
        AddDirItem(focusMenu, TesserGridStrings.T("Focus Right"), () => _ = _app.Core.FocusNeighborAsync(GridDirection.Right));
        AddDirItem(focusMenu, TesserGridStrings.T("Focus Up"), () => _ = _app.Core.FocusNeighborAsync(GridDirection.Up));
        AddDirItem(focusMenu, TesserGridStrings.T("Focus Down"), () => _ = _app.Core.FocusNeighborAsync(GridDirection.Down));
        _menu.Items.Add(focusMenu);

        var swapMenu = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Swap Window"))
        {
            Enabled = !settings.IsPaused,
        };
        AddDirItem(swapMenu, TesserGridStrings.T("Swap Window Left"), () => _app.Core.SwapFrontWindow(GridDirection.Left, true));
        AddDirItem(swapMenu, TesserGridStrings.T("Swap Window Right"), () => _app.Core.SwapFrontWindow(GridDirection.Right, true));
        AddDirItem(swapMenu, TesserGridStrings.T("Swap Window Up"), () => _app.Core.SwapFrontWindow(GridDirection.Up, true));
        AddDirItem(swapMenu, TesserGridStrings.T("Swap Window Down"), () => _app.Core.SwapFrontWindow(GridDirection.Down, true));
        _menu.Items.Add(swapMenu);

        var allDesktops = _app.GetWorkspaces(activeDisplayId);
        var moveDestMenu = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Move to Desktop / Workspace"))
        {
            Enabled = !settings.IsPaused,
        };
        var prevDeskItem = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Move Window to Previous Desktop"))
        {
            Enabled = allDesktops.Count >= 2,
        };
        prevDeskItem.Click += (_, _) => _app.Core.MoveFrontWindowToAdjacentDesktop(-1, true);
        var nextDeskItem = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Move Window to Next Desktop"))
        {
            Enabled = allDesktops.Count >= 2,
        };
        nextDeskItem.Click += (_, _) => _app.Core.MoveFrontWindowToAdjacentDesktop(1, true);
        moveDestMenu.DropDownItems.Add(prevDeskItem);
        moveDestMenu.DropDownItems.Add(nextDeskItem);

        if (allDesktops.Count > 0)
        {
            moveDestMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
            foreach (var desk in allDesktops)
            {
                var capturedDeskId = desk.Id;
                var dItem = new WinForms.ToolStripMenuItem(_app.Core.DisplayNameForWorkspace(desk))
                {
                    Enabled = !desk.IsCurrent,
                };
                dItem.Click += (_, _) => _app.Core.MoveFrontWindowToDesktop(capturedDeskId, true);
                moveDestMenu.DropDownItems.Add(dItem);
            }
        }
        if (logicalWorkspaces.Count > 0)
        {
            moveDestMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
            foreach (var ws in logicalWorkspaces)
            {
                var capturedWsId = ws.Id;
                var wItem = new WinForms.ToolStripMenuItem($"Send App → {ws.DisplayName}");
                wItem.Click += (_, _) => _app.Core.SendFrontWindowAppToLogicalWorkspace(capturedWsId, true);
                moveDestMenu.DropDownItems.Add(wItem);
            }
        }
        _menu.Items.Add(moveDestMenu);

        var rulesItem = new WinForms.ToolStripMenuItem($"{TesserGridStrings.T("App Rules")}…");
        rulesItem.Click += (_, _) => _app.OpenSettings(SettingsTab.AppRules);
        _menu.Items.Add(rulesItem);

        if (logicalWorkspaces.Count == 0)
        {
            var configureWsItem = new WinForms.ToolStripMenuItem("Configure Workspaces…");
            configureWsItem.Click += (_, _) => _app.OpenSettings(SettingsTab.Workspaces);
            _menu.Items.Add(configureWsItem);
        }

        // Switch Layout submenu (grouped Default / Custom)
        var switchMenu = new WinForms.ToolStripMenuItem("Switch Layout");
        var defaultLayouts = _app.Core.DefaultLayouts;
        var customLayouts = _app.Core.CustomLayouts;

        if (defaultLayouts.Count > 0)
        {
            switchMenu.DropDownItems.Add(new WinForms.ToolStripMenuItem("Default") { Enabled = false });
            foreach (var layout in defaultLayouts)
            {
                var item = new WinForms.ToolStripMenuItem($"{layout.Name}  ({layout.SummaryLabel})")
                {
                    Checked = string.Equals(layout.Id, activeLayout.Id, StringComparison.Ordinal),
                };
                var id = layout.Id;
                item.Click += (_, _) => _app.SelectLayoutWithEditorGuard(id, activeDisplayId, activeSpaceId);
                switchMenu.DropDownItems.Add(item);
            }
        }

        if (customLayouts.Count > 0)
        {
            if (defaultLayouts.Count > 0) switchMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
            switchMenu.DropDownItems.Add(new WinForms.ToolStripMenuItem("Custom") { Enabled = false });
            foreach (var layout in customLayouts)
            {
                var item = new WinForms.ToolStripMenuItem($"{layout.Name}  ({layout.SummaryLabel})")
                {
                    Checked = string.Equals(layout.Id, activeLayout.Id, StringComparison.Ordinal),
                };
                var id = layout.Id;
                item.Click += (_, _) => _app.SelectLayoutWithEditorGuard(id, activeDisplayId, activeSpaceId);
                switchMenu.DropDownItems.Add(item);
            }
        }

        if (!string.IsNullOrWhiteSpace(activeSpaceId))
        {
            switchMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
            var setMonitorDefault = new WinForms.ToolStripMenuItem("Set Current Layout as Monitor Default");
            setMonitorDefault.Click += (_, _) => _app.SelectLayoutWithEditorGuard(activeLayout.Id, activeDisplayId, spaceId: null);
            switchMenu.DropDownItems.Add(setMonitorDefault);

            if (_app.State.HasWorkspaceAssignment(activeDisplayId, activeSpaceId))
            {
                var clearOverride = new WinForms.ToolStripMenuItem($"Use Monitor Default on {customDesktopName}");
                clearOverride.Click += (_, _) => _app.Core.ClearWorkspaceOverride(activeDisplayId, activeSpaceId);
                switchMenu.DropDownItems.Add(clearOverride);
            }
        }
        _menu.Items.Add(switchMenu);

        // Window Gap submenu
        var gapMenu = new WinForms.ToolStripMenuItem($"Window Gap: {(int)Math.Round(activeLayout.CellGap)} px");
        foreach (var preset in new[] { 0, 4, 6, 8, 12, 16, 20, 24, 32 })
        {
            var p = preset;
            var item = new WinForms.ToolStripMenuItem($"{p} px")
            {
                Checked = Math.Abs(activeLayout.CellGap - p) < 0.5,
            };
            item.Click += (_, _) => _app.Core.SetActiveWindowGap(p);
            gapMenu.DropDownItems.Add(item);
        }
        gapMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
        var incGap = new WinForms.ToolStripMenuItem("Increase Gap (+2 px)");
        incGap.Click += (_, _) => _app.Core.SetActiveWindowGap(activeLayout.CellGap + 2);
        var decGap = new WinForms.ToolStripMenuItem("Decrease Gap (−2 px)");
        decGap.Click += (_, _) => _app.Core.SetActiveWindowGap(activeLayout.CellGap - 2);
        gapMenu.DropDownItems.Add(incGap);
        gapMenu.DropDownItems.Add(decGap);
        _menu.Items.Add(gapMenu);

        // Screen Margin submenu
        var marginMenu = new WinForms.ToolStripMenuItem($"Screen Margin: {(int)Math.Round(activeLayout.OuterMargin)} px");
        foreach (var preset in new[] { 0, 4, 8, 12, 16, 24 })
        {
            var p = preset;
            var item = new WinForms.ToolStripMenuItem($"{p} px")
            {
                Checked = Math.Abs(activeLayout.OuterMargin - p) < 0.5,
            };
            item.Click += (_, _) => _app.Core.SetActiveOuterMargin(p);
            marginMenu.DropDownItems.Add(item);
        }
        _menu.Items.Add(marginMenu);

        // Adjust Rows & Columns / Equalize Dynamic Splits
        if (activeLayout.IsMosaic)
        {
            var eqMosaic = new WinForms.ToolStripMenuItem("Equalize Dynamic Splits");
            eqMosaic.Click += (_, _) => _app.Core.EqualizeActiveLayout();
            _menu.Items.Add(eqMosaic);
        }
        else
        {
            var adjustMenu = new WinForms.ToolStripMenuItem("Adjust Rows & Columns");
            var addCol = new WinForms.ToolStripMenuItem("Add Column");
            addCol.Click += (_, _) => _app.Core.AddTrackToActiveLayout(TrackAxis.Column);
            var remCol = new WinForms.ToolStripMenuItem("Remove Column") { Enabled = activeLayout.ColumnCount > 1 };
            remCol.Click += (_, _) => _app.Core.RemoveTrackFromActiveLayout(TrackAxis.Column);
            var addRow = new WinForms.ToolStripMenuItem("Add Row");
            addRow.Click += (_, _) => _app.Core.AddTrackToActiveLayout(TrackAxis.Row);
            var remRow = new WinForms.ToolStripMenuItem("Remove Row") { Enabled = activeLayout.RowCount > 1 };
            remRow.Click += (_, _) => _app.Core.RemoveTrackFromActiveLayout(TrackAxis.Row);
            var eqAll = new WinForms.ToolStripMenuItem("Equalize All Tracks");
            eqAll.Click += (_, _) => _app.Core.EqualizeActiveLayout();

            adjustMenu.DropDownItems.Add(addCol);
            adjustMenu.DropDownItems.Add(remCol);
            adjustMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
            adjustMenu.DropDownItems.Add(addRow);
            adjustMenu.DropDownItems.Add(remRow);
            adjustMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
            adjustMenu.DropDownItems.Add(eqAll);
            _menu.Items.Add(adjustMenu);
        }

        _menu.Items.Add(new WinForms.ToolStripSeparator());

        // Snap Front Window submenu
        var snapMenu = BuildSnapFrontWindowMenu(activeLayout, activeDisplay);
        _menu.Items.Add(snapMenu);

        var undoItem = new WinForms.ToolStripMenuItem("Undo Last Snap");
        undoItem.Click += (_, _) => _app.Core.UndoLastSnap(showFeedback: true);
        _menu.Items.Add(undoItem);

        _menu.Items.Add(new WinForms.ToolStripSeparator());

        // Feature toggles
        var pauseToggle = new WinForms.ToolStripMenuItem(
            settings.IsPaused ? TesserGridStrings.T("Resume TesserGrid") : TesserGridStrings.T("Pause TesserGrid"))
        {
            Checked = settings.IsPaused,
        };
        pauseToggle.Click += (_, _) => _app.Core.TogglePause(showFeedback: true);
        _menu.Items.Add(pauseToggle);

        var dragToggle = new WinForms.ToolStripMenuItem("Drag-to-Snap Overlay")
        {
            Checked = settings.EnableDragToSnap,
        };
        dragToggle.Click += (_, _) => _app.UpdateSettings(s => s with { EnableDragToSnap = !s.EnableDragToSnap });
        _menu.Items.Add(dragToggle);

        var autoTileToggle = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Automatically Tile Windows"))
        {
            Checked = settings.AutomaticTiling,
            Enabled = !settings.IsPaused,
        };
        autoTileToggle.Click += (_, _) => _app.UpdateSettings(s => s with { AutomaticTiling = !s.AutomaticTiling });
        _menu.Items.Add(autoTileToggle);

        var linkedToggle = new WinForms.ToolStripMenuItem("Linked Window Resizing")
        {
            Checked = settings.EnableLinkedWindowResizing,
            Enabled = !settings.LockGridLayout,
        };
        linkedToggle.Click += (_, _) => _app.UpdateSettings(s => s with { EnableLinkedWindowResizing = !s.EnableLinkedWindowResizing });
        _menu.Items.Add(linkedToggle);

        var lockToggle = new WinForms.ToolStripMenuItem("Lock Grid Layout")
        {
            Checked = settings.LockGridLayout,
        };
        lockToggle.Click += (_, _) => _app.Core.ToggleLockGridLayout(showFeedback: true);
        _menu.Items.Add(lockToggle);

        // Drag Trigger submenu
        var triggerMenu = new WinForms.ToolStripMenuItem($"Drag Trigger: {settings.DragTrigger.DisplayName()}");
        foreach (var trig in ModifierLabels.AllDragTriggers)
        {
            var t = trig;
            var item = new WinForms.ToolStripMenuItem(t.DisplayName())
            {
                Checked = settings.DragTrigger == t,
            };
            item.Click += (_, _) => _app.UpdateSettings(s => s with { DragTrigger = t });
            triggerMenu.DropDownItems.Add(item);
        }
        _menu.Items.Add(triggerMenu);

        _menu.Items.Add(new WinForms.ToolStripSeparator());

        // App actions
        switch (_app.UpdateChecker.State)
        {
            case UpdateCheckState.Downloading dl:
                _menu.Items.Add(new WinForms.ToolStripMenuItem($"Downloading {dl.TagName}…") { Enabled = false });
                break;
            case UpdateCheckState.Installing inst:
                _menu.Items.Add(new WinForms.ToolStripMenuItem($"Installing {inst.TagName}…") { Enabled = false });
                break;
            case UpdateCheckState.Relaunching:
                _menu.Items.Add(new WinForms.ToolStripMenuItem("Relaunching TesserGrid…") { Enabled = false });
                break;
            case UpdateCheckState.Available avail when avail.CanInstallDirectly && UpdateChecker.CanInstallInPlace:
                var installItem = new WinForms.ToolStripMenuItem($"Install Update ({avail.TagName}) & Relaunch");
                var capturedAvail = avail;
                installItem.Click += (_, _) => _ = _app.InstallAvailableUpdateAsync(capturedAvail, showErrorDialog: true);
                _menu.Items.Add(installItem);
                break;
            case UpdateCheckState.Available avail:
                var openReleaseItem = new WinForms.ToolStripMenuItem($"Update Available ({avail.TagName})…");
                var releaseUrl = avail.ReleaseUrl;
                openReleaseItem.Click += (_, _) => AppController.OpenUrl(releaseUrl);
                _menu.Items.Add(openReleaseItem);
                break;
            default:
                var updateItem = new WinForms.ToolStripMenuItem("Check for Updates…");
                updateItem.Click += (_, _) => _ = _app.CheckForUpdatesInteractiveAsync(showDialogWhenUpToDate: true);
                _menu.Items.Add(updateItem);
                break;
        }

        var aboutItem = new WinForms.ToolStripMenuItem("About TesserGrid");
        aboutItem.Click += (_, _) => _app.OpenSettings(SettingsTab.About);
        _menu.Items.Add(aboutItem);

        var settingsItem = new WinForms.ToolStripMenuItem("Settings…");
        settingsItem.Click += (_, _) => _app.OpenSettings(SettingsTab.General);
        _menu.Items.Add(settingsItem);

        _menu.Items.Add(new WinForms.ToolStripSeparator());

        var quitItem = new WinForms.ToolStripMenuItem("Quit TesserGrid");
        quitItem.Click += (_, _) => _app.QuitApplication();
        _menu.Items.Add(quitItem);
    }

    private WinForms.ToolStripMenuItem BuildSnapFrontWindowMenu(GridLayout layout, DisplayInfo? display)
    {
        var snapMenu = new WinForms.ToolStripMenuItem("Snap Front Window");

        var fullItem = new WinForms.ToolStripMenuItem("Full Grid");
        fullItem.Click += (_, _) => _app.Core.SnapFrontWindowFullGrid(showFeedback: true);
        snapMenu.DropDownItems.Add(fullItem);

        var centerItem = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Center Window"));
        centerItem.Click += (_, _) => _app.Core.CenterFrontWindow(showFeedback: true);
        snapMenu.DropDownItems.Add(centerItem);

        var halvesQuartersMenu = new WinForms.ToolStripMenuItem(TesserGridStrings.T("Halves & Quarters"));
        AddDirItem(halvesQuartersMenu, TesserGridStrings.T("Left Half"), () => _app.Core.SnapFrontWindowHalf(GridDirection.Left, true));
        AddDirItem(halvesQuartersMenu, TesserGridStrings.T("Right Half"), () => _app.Core.SnapFrontWindowHalf(GridDirection.Right, true));
        AddDirItem(halvesQuartersMenu, TesserGridStrings.T("Top Half"), () => _app.Core.SnapFrontWindowHalf(GridDirection.Up, true));
        AddDirItem(halvesQuartersMenu, TesserGridStrings.T("Bottom Half"), () => _app.Core.SnapFrontWindowHalf(GridDirection.Down, true));
        halvesQuartersMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
        AddDirItem(halvesQuartersMenu, TesserGridStrings.T("Top-Left Quarter"), () => _app.Core.SnapFrontWindowQuarter(GridDirection.Left, GridDirection.Up, true));
        AddDirItem(halvesQuartersMenu, TesserGridStrings.T("Top-Right Quarter"), () => _app.Core.SnapFrontWindowQuarter(GridDirection.Right, GridDirection.Up, true));
        AddDirItem(halvesQuartersMenu, TesserGridStrings.T("Bottom-Left Quarter"), () => _app.Core.SnapFrontWindowQuarter(GridDirection.Left, GridDirection.Down, true));
        AddDirItem(halvesQuartersMenu, TesserGridStrings.T("Bottom-Right Quarter"), () => _app.Core.SnapFrontWindowQuarter(GridDirection.Right, GridDirection.Down, true));
        snapMenu.DropDownItems.Add(halvesQuartersMenu);

        if (layout.IsMosaic)
        {
            var bounds = display?.WorkArea ?? new GridRect(0, 0, 1920, 1080);
            var tiles = FrameCalculator.ResolveTiles(layout, bounds);
            if (tiles.Count > 0)
            {
                snapMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
                foreach (var tile in tiles)
                {
                    var target = tile.Target;
                    var item = new WinForms.ToolStripMenuItem(tile.Label);
                    item.Click += (_, _) => _app.Core.SnapFrontWindow(target, showFeedback: true);
                    snapMenu.DropDownItems.Add(item);
                }
            }
        }
        else
        {
            // Quick Spans
            if (layout.ColumnCount >= 2 || layout.RowCount >= 2)
            {
                var quickMenu = new WinForms.ToolStripMenuItem("Quick Spans");
                if (layout.ColumnCount >= 2)
                {
                    var midCol = layout.ColumnCount / 2;
                    var leftHalf = new WinForms.ToolStripMenuItem("Left Half");
                    leftHalf.Click += (_, _) => _app.Core.SnapFrontWindow(
                        new SnapTarget.Regular(new CellSpan(0, layout.RowCount - 1, 0, midCol - 1)), true);
                    var rightHalf = new WinForms.ToolStripMenuItem("Right Half");
                    rightHalf.Click += (_, _) => _app.Core.SnapFrontWindow(
                        new SnapTarget.Regular(new CellSpan(0, layout.RowCount - 1, midCol, layout.ColumnCount - 1)), true);
                    quickMenu.DropDownItems.Add(leftHalf);
                    quickMenu.DropDownItems.Add(rightHalf);
                }
                if (layout.RowCount >= 2)
                {
                    var midRow = layout.RowCount / 2;
                    var topHalf = new WinForms.ToolStripMenuItem("Top Half");
                    topHalf.Click += (_, _) => _app.Core.SnapFrontWindow(
                        new SnapTarget.Regular(new CellSpan(0, midRow - 1, 0, layout.ColumnCount - 1)), true);
                    var bottomHalf = new WinForms.ToolStripMenuItem("Bottom Half");
                    bottomHalf.Click += (_, _) => _app.Core.SnapFrontWindow(
                        new SnapTarget.Regular(new CellSpan(midRow, layout.RowCount - 1, 0, layout.ColumnCount - 1)), true);
                    quickMenu.DropDownItems.Add(topHalf);
                    quickMenu.DropDownItems.Add(bottomHalf);
                }
                snapMenu.DropDownItems.Add(quickMenu);
            }

            // Per-row cell submenus
            snapMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
            for (var r = 0; r < layout.RowCount; r++)
            {
                var rowMenu = new WinForms.ToolStripMenuItem($"Row {r + 1}");
                for (var c = 0; c < layout.ColumnCount; c++)
                {
                    var span = CellSpan.Single(r, c);
                    var cellItem = new WinForms.ToolStripMenuItem($"R{r + 1} · C{c + 1}");
                    cellItem.Click += (_, _) => _app.Core.SnapFrontWindow(new SnapTarget.Regular(span), true);
                    rowMenu.DropDownItems.Add(cellItem);
                }
                snapMenu.DropDownItems.Add(rowMenu);
            }
        }

        // Move / Expand / Shrink
        snapMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());

        var moveMenu = new WinForms.ToolStripMenuItem("Move Window");
        AddDirItem(moveMenu, "Left", () => _app.Core.MoveFrontWindow(GridDirection.Left, true));
        AddDirItem(moveMenu, "Right", () => _app.Core.MoveFrontWindow(GridDirection.Right, true));
        AddDirItem(moveMenu, "Up", () => _app.Core.MoveFrontWindow(GridDirection.Up, true));
        AddDirItem(moveMenu, "Down", () => _app.Core.MoveFrontWindow(GridDirection.Down, true));
        moveMenu.DropDownItems.Add(new WinForms.ToolStripSeparator());
        AddDirItem(moveMenu, "Next Display", () => _app.Core.MoveFrontWindowToAdjacentDisplay(1, true));
        AddDirItem(moveMenu, "Previous Display", () => _app.Core.MoveFrontWindowToAdjacentDisplay(-1, true));
        snapMenu.DropDownItems.Add(moveMenu);

        var expandMenu = new WinForms.ToolStripMenuItem("Expand Span");
        AddDirItem(expandMenu, "Left", () => _app.Core.ExpandFrontWindow(GridDirection.Left, true));
        AddDirItem(expandMenu, "Right", () => _app.Core.ExpandFrontWindow(GridDirection.Right, true));
        AddDirItem(expandMenu, "Up", () => _app.Core.ExpandFrontWindow(GridDirection.Up, true));
        AddDirItem(expandMenu, "Down", () => _app.Core.ExpandFrontWindow(GridDirection.Down, true));
        snapMenu.DropDownItems.Add(expandMenu);

        var shrinkMenu = new WinForms.ToolStripMenuItem("Shrink Span");
        AddDirItem(shrinkMenu, "From Right", () => _app.Core.ShrinkFrontWindow(GridDirection.Left, true));
        AddDirItem(shrinkMenu, "From Left", () => _app.Core.ShrinkFrontWindow(GridDirection.Right, true));
        AddDirItem(shrinkMenu, "From Bottom", () => _app.Core.ShrinkFrontWindow(GridDirection.Up, true));
        AddDirItem(shrinkMenu, "From Top", () => _app.Core.ShrinkFrontWindow(GridDirection.Down, true));
        snapMenu.DropDownItems.Add(shrinkMenu);

        return snapMenu;
    }

    private static void AddDirItem(WinForms.ToolStripMenuItem parent, string label, Action onClick)
    {
        var item = new WinForms.ToolStripMenuItem(label);
        item.Click += (_, _) => onClick();
        parent.DropDownItems.Add(item);
    }

    private static Drawing.Icon LoadEmbeddedIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Resources/tessergrid.ico", UriKind.Absolute);
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo is not null)
            {
                using var stream = streamInfo.Stream;
                return new Drawing.Icon(stream);
            }
        }
        catch
        {
            // Fallback
        }
        return Drawing.SystemIcons.Application;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _app.StateChanged -= OnAppStateChanged;
        DisposeToolStripItems(_menu.Items);
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _appIcon.Dispose();
    }
}
