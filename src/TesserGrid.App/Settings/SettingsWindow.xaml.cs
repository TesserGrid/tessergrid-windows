using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using TesserGrid.App.Native;
using TesserGrid.App.State;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.Settings;

public partial class SettingsWindow : Window
{
    private sealed record TriggerItem(string Label, DragTriggerModifier Value)
    {
        public override string ToString() => Label;
    }

    private sealed record SweepItem(string Label, SweepModifier Value)
    {
        public override string ToString() => Label;
    }

    private sealed record DisplayItem(string Label, DisplayInfo Display)
    {
        public override string ToString() => Label;
    }

    private sealed record WorkspaceDropdownItem(string Label, string? SpaceId)
    {
        public override string ToString() => Label;
    }

    private sealed record RunningAppDropdownItem(string Label, string AppId)
    {
        public override string ToString() => Label;
    }

    private readonly AppController _app;
    private bool _suppressEvents;
    private string? _selectedDisplayId;
    private string? _selectedSpaceId;

    internal SettingsWindow(AppController app, SettingsTab initialTab)
    {
        InitializeComponent();
        _app = app;

        SourceInitialized += (_, _) => ApplyTheme();
        Loaded += (_, _) =>
        {
            SelectTab(initialTab);
            RefreshAllTabs();
        };

        _app.StateChanged += OnAppStateChanged;
        _app.UpdateChecker.StateChanged += OnUpdateStateChanged;
        Closed += (_, _) =>
        {
            _app.StateChanged -= OnAppStateChanged;
            _app.UpdateChecker.StateChanged -= OnUpdateStateChanged;
            _app.SetHotkeysPaused(false);
        };
    }

    internal void SelectTab(SettingsTab tab)
    {
        MainTabs.SelectedIndex = tab switch
        {
            SettingsTab.General => 0,
            SettingsTab.Shortcuts => 1,
            SettingsTab.GridAndSpacing => 2,
            SettingsTab.ExcludedApps => 3,
            SettingsTab.About => 4,
            _ => 0,
        };
    }

    private void ApplyTheme()
    {
        // Keep SettingsWindow in crisp native light surface so standard WPF TabControl/ComboBox/CheckBox
        // controls always have high-contrast readable text on Windows 10 & 11.
        Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF6, 0xFA));
        Foreground = new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x21));
    }

    private void OnAppStateChanged()
    {
        Dispatcher.BeginInvoke(RefreshAllTabs);
    }

    private void OnUpdateStateChanged(UpdateCheckState state)
    {
        Dispatcher.BeginInvoke(() => UpdateStatusLabels(state));
    }

    private void RefreshAllTabs()
    {
        _suppressEvents = true;
        try
        {
            RefreshGeneralTab();
            RefreshShortcutsTab();
            RefreshGridAndSpacingTab();
            RefreshExcludedAppsTab();
            AboutVersionText.Text = $"Version {UpdateChecker.CurrentVersionString}";
            UpdateStatusLabels(_app.UpdateChecker.State);
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    // =========================================================================
    // General Tab
    // =========================================================================
    private void RefreshGeneralTab()
    {
        var s = _app.State.Settings;

        EnableDragCheck.IsChecked = s.EnableDragToSnap;
        AutoSpanCheck.IsChecked = s.EnableDividerAutoSpan;
        DividerThresholdSlider.Value = Math.Clamp(s.DividerSpanThreshold, 8, 48);
        DividerThresholdSlider.IsEnabled = s.EnableDividerAutoSpan;
        DividerThresholdText.Text = $"{(int)Math.Round(s.DividerSpanThreshold)} px";

        LinkedResizeCheck.IsChecked = s.EnableLinkedWindowResizing;
        LinkedResizeCheck.IsEnabled = !s.LockGridLayout;
        LockGridCheck.IsChecked = s.LockGridLayout;
        LaunchAtLoginCheck.IsChecked = s.LaunchAtLogin;

        DragTriggerCombo.Items.Clear();
        foreach (var t in ModifierLabels.AllDragTriggers)
        {
            var item = new TriggerItem(t.DisplayName(), t);
            DragTriggerCombo.Items.Add(item);
            if (t == s.DragTrigger) DragTriggerCombo.SelectedItem = item;
        }

        SweepModifierCombo.Items.Clear();
        foreach (var m in ModifierLabels.AllSweepModifiers)
        {
            var item = new SweepItem(m.DisplayName(), m);
            SweepModifierCombo.Items.Add(item);
            if (m == s.SweepModifier) SweepModifierCombo.SelectedItem = item;
        }
    }

    private void OnGeneralChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        _app.UpdateSettings(s => s with
        {
            EnableDragToSnap = EnableDragCheck.IsChecked == true,
            EnableDividerAutoSpan = AutoSpanCheck.IsChecked == true,
            EnableLinkedWindowResizing = LinkedResizeCheck.IsChecked == true,
            LockGridLayout = LockGridCheck.IsChecked == true,
            LaunchAtLogin = LaunchAtLoginCheck.IsChecked == true,
        });
    }

    private void OnGeneralComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        var drag = DragTriggerCombo.SelectedItem is TriggerItem ti ? ti.Value : _app.State.Settings.DragTrigger;
        var sweep = SweepModifierCombo.SelectedItem is SweepItem si ? si.Value : _app.State.Settings.SweepModifier;
        _app.UpdateSettings(s => s with { DragTrigger = drag, SweepModifier = sweep });
    }

    private void OnDividerThresholdChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents) return;
        var val = Math.Round(e.NewValue);
        DividerThresholdText.Text = $"{(int)val} px";
        _app.UpdateSettings(s => s with { DividerSpanThreshold = val });
    }

    private void OnResetOptionsClick(object sender, RoutedEventArgs e)
    {
        var res = MessageBox.Show(
            this,
            "Reset all General settings, Shortcuts, and Excluded Apps back to factory defaults? Your saved grid layouts will not be touched.",
            "Reset Options",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (res == MessageBoxResult.Yes)
        {
            _app.ResetAllSettingsToDefaults();
        }
    }

    // =========================================================================
    // Shortcuts Tab
    // =========================================================================
    private void RefreshShortcutsTab()
    {
        ShortcutsListPanel.Children.Clear();
        var bindings = _app.State.Settings.Shortcuts;
        var conflicts = ShortcutCatalog.FindConflicts(bindings, _app.FailedShortcutActions);

        if (conflicts.Count > 0)
        {
            ShortcutConflictBanner.Visibility = Visibility.Visible;
            ShortcutConflictText.Text = conflicts.Count == 1
                ? "1 shortcut has a conflict or could not be registered with Windows. Check the highlighted row below."
                : $"{conflicts.Count} shortcuts have conflicts or could not be registered with Windows. Check the highlighted rows below.";
        }
        else
        {
            ShortcutConflictBanner.Visibility = Visibility.Collapsed;
        }

        foreach (var category in new[]
                 {
                     ShortcutCategory.Move,
                     ShortcutCategory.Expand,
                     ShortcutCategory.Shrink,
                     ShortcutCategory.Workspace,
                 })
        {
            ShortcutsListPanel.Children.Add(new TextBlock
            {
                Text = ShortcutCatalog.CategoryLabels[category],
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, ShortcutsListPanel.Children.Count == 0 ? 0 : 14, 0, 6),
            });

            foreach (var action in ShortcutCatalog.AllActions)
            {
                var meta = ShortcutCatalog.Metadata[action];
                if (meta.Category != category) continue;

                var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleText = new TextBlock
                {
                    Text = meta.Title,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 13,
                };
                Grid.SetColumn(titleText, 0);
                row.Children.Add(titleText);

                if (conflicts.TryGetValue(action, out var reasons))
                {
                    var warn = new TextBlock
                    {
                        Text = "⚠",
                        Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)),
                        FontSize = 14,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 8, 0),
                        ToolTip = string.Join("\n", reasons),
                    };
                    Grid.SetColumn(warn, 1);
                    row.Children.Add(warn);
                }

                var capturedAction = action;
                var recorder = new ShortcutRecorderControl
                {
                    Binding = bindings.TryGetValue(action, out var b) ? b : null,
                };
                recorder.RecordingStateChanged += recording => _app.SetHotkeysPaused(recording);
                recorder.BindingChanged += next => _app.SetShortcut(capturedAction, next);
                Grid.SetColumn(recorder, 2);
                row.Children.Add(recorder);

                var clearBtn = new Button
                {
                    Content = "×",
                    Width = 26,
                    Height = 28,
                    Margin = new Thickness(6, 0, 0, 0),
                    ToolTip = "Clear shortcut",
                };
                clearBtn.Click += (_, _) => _app.SetShortcut(capturedAction, null);
                Grid.SetColumn(clearBtn, 3);
                row.Children.Add(clearBtn);

                ShortcutsListPanel.Children.Add(row);
            }
        }
    }

    private void OnResetShortcutsClick(object sender, RoutedEventArgs e)
    {
        _app.ResetShortcutsToDefaults();
    }

    // =========================================================================
    // Grid & Spacing Tab
    // =========================================================================
    private void RefreshGridAndSpacingTab()
    {
        var displays = _app.GetDisplays();
        if (displays.Count == 0) return;

        var selectedDisplay = displays.FirstOrDefault(d => string.Equals(d.Id, _selectedDisplayId, StringComparison.Ordinal))
                              ?? DisplayHelpers.PrimaryDisplay(displays)
                              ?? displays[0];
        _selectedDisplayId = selectedDisplay.Id;

        GridMonitorCombo.Items.Clear();
        foreach (var d in displays)
        {
            var label = DisplayHelpers.DisambiguatedDisplayName(d, displays) + (d.IsPrimary ? " (Primary)" : "");
            var item = new DisplayItem(label, d);
            GridMonitorCombo.Items.Add(item);
            if (d.Id == selectedDisplay.Id) GridMonitorCombo.SelectedItem = item;
        }

        // Workspaces dropdown
        var workspaces = _app.GetWorkspaces(selectedDisplay.Id);
        GridWorkspaceCombo.Items.Clear();
        var defaultWsItem = new WorkspaceDropdownItem("All Desktops (Monitor Default)", null);
        GridWorkspaceCombo.Items.Add(defaultWsItem);
        WorkspaceDropdownItem selectedWsItem = defaultWsItem;

        foreach (var ws in workspaces)
        {
            var hasOverride = _app.State.HasWorkspaceAssignment(selectedDisplay.Id, ws.Id);
            var suffix = (ws.IsCurrent ? " (Active)" : "") + (hasOverride ? " • Custom" : "");
            var item = new WorkspaceDropdownItem($"{ws.Name}{suffix}", ws.Id);
            GridWorkspaceCombo.Items.Add(item);
            if (string.Equals(_selectedSpaceId, ws.Id, StringComparison.Ordinal))
            {
                selectedWsItem = item;
            }
        }
        GridWorkspaceCombo.SelectedItem = selectedWsItem;
        _selectedSpaceId = selectedWsItem.SpaceId;

        // Assigned Grid dropdown (grouped Default / Custom)
        var resolvedLayout = _app.State.ResolveLayoutForWorkspace(selectedDisplay.Id, _selectedSpaceId);
        GridLayoutCombo.Items.Clear();
        ComboBoxItem? toSelect = null;

        var defaults = _app.Core.DefaultLayouts;
        var customs = _app.Core.CustomLayouts;
        if (defaults.Count > 0)
        {
            GridLayoutCombo.Items.Add(new ComboBoxItem { Content = "── Default ──", IsEnabled = false, FontWeight = FontWeights.SemiBold });
            foreach (var l in defaults)
            {
                var cbi = new ComboBoxItem { Content = $"{l.Name} ({l.SummaryLabel})", Tag = l.Id };
                GridLayoutCombo.Items.Add(cbi);
                if (l.Id == resolvedLayout.Id) toSelect = cbi;
            }
        }
        if (customs.Count > 0)
        {
            GridLayoutCombo.Items.Add(new ComboBoxItem { Content = "── Custom ──", IsEnabled = false, FontWeight = FontWeights.SemiBold });
            foreach (var l in customs)
            {
                var cbi = new ComboBoxItem { Content = $"{l.Name} ({l.SummaryLabel})", Tag = l.Id };
                GridLayoutCombo.Items.Add(cbi);
                if (l.Id == resolvedLayout.Id) toSelect = cbi;
            }
        }
        if (toSelect is not null) GridLayoutCombo.SelectedItem = toSelect;

        // Override helpers
        var showClearOverride = !string.IsNullOrWhiteSpace(_selectedSpaceId) &&
                                _app.State.HasWorkspaceAssignment(selectedDisplay.Id, _selectedSpaceId);
        UseMonitorDefaultBtn.Visibility = showClearOverride ? Visibility.Visible : Visibility.Collapsed;

        var knownIds = new HashSet<string>(workspaces.Select(w => w.Id), StringComparer.Ordinal);
        var unusedCount = _app.State.UnusedWorkspaceAssignmentCount(knownIds);
        if (unusedCount > 0)
        {
            ClearUnusedOverridesBtn.Visibility = Visibility.Visible;
            ClearUnusedOverridesBtn.Content = $"Clear Unused Overrides ({unusedCount})";
        }
        else
        {
            ClearUnusedOverridesBtn.Visibility = Visibility.Collapsed;
        }

        // Spacing sliders
        SettingsGapSlider.Value = Math.Clamp(Math.Round(resolvedLayout.CellGap), 0, 48);
        SettingsGapText.Text = $"{(int)Math.Round(resolvedLayout.CellGap)} px";
        SettingsMarginSlider.Value = Math.Clamp(Math.Round(resolvedLayout.OuterMargin), 0, 48);
        SettingsMarginText.Text = $"{(int)Math.Round(resolvedLayout.OuterMargin)} px";

        // Miniature Grid Preview
        RenderGridPreview(resolvedLayout);
    }

    private void RenderGridPreview(GridLayout layout)
    {
        GridPreviewCanvas.Children.Clear();
        var bounds = new GridRect(0, 0, GridPreviewCanvas.Width, GridPreviewCanvas.Height);
        var previewLayout = layout with
        {
            OuterMargin = Math.Min(12, Math.Max(4, layout.OuterMargin * 0.45)),
            CellGap = Math.Min(10, Math.Max(2, layout.CellGap * 0.45)),
        };

        var accent = SystemThemeObserver.GetAccentColor();
        var tiles = FrameCalculator.ResolveTiles(previewLayout, bounds);
        foreach (var tile in tiles)
        {
            var border = new Border
            {
                Width = Math.Max(4, tile.Rect.Width),
                Height = Math.Max(4, tile.Rect.Height),
                CornerRadius = new CornerRadius(5),
                Background = new SolidColorBrush(Color.FromArgb(60, accent.R, accent.G, accent.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(180, accent.R, accent.G, accent.B)),
                BorderThickness = new Thickness(1),
                Child = tile.Rect.Width >= 42 && tile.Rect.Height >= 22
                    ? new TextBlock
                    {
                        Text = tile.Label,
                        Foreground = Brushes.White,
                        FontSize = 9.5,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    }
                    : null,
            };
            Canvas.SetLeft(border, tile.Rect.X);
            Canvas.SetTop(border, tile.Rect.Y);
            GridPreviewCanvas.Children.Add(border);
        }
    }

    private void OnGridMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (GridMonitorCombo.SelectedItem is DisplayItem item)
        {
            _selectedDisplayId = item.Display.Id;
            RefreshAllTabs();
        }
    }

    private void OnGridWorkspaceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (GridWorkspaceCombo.SelectedItem is WorkspaceDropdownItem item)
        {
            _selectedSpaceId = item.SpaceId;
            RefreshAllTabs();
        }
    }

    private void OnGridLayoutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || string.IsNullOrWhiteSpace(_selectedDisplayId)) return;
        if (GridLayoutCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is string layoutId)
        {
            _app.SelectLayoutWithEditorGuard(layoutId, _selectedDisplayId, _selectedSpaceId, dialogOwner: this);
        }
    }

    private void OnUseMonitorDefaultClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_selectedDisplayId) && !string.IsNullOrWhiteSpace(_selectedSpaceId))
        {
            _app.Core.ClearWorkspaceOverride(_selectedDisplayId, _selectedSpaceId);
        }
    }

    private void OnClearUnusedOverridesClick(object sender, RoutedEventArgs e)
    {
        _app.ClearUnusedWorkspaceOverrides();
    }

    private void OnOpenGridEditorClick(object sender, RoutedEventArgs e)
    {
        var display = _app.GetDisplays().FirstOrDefault(d => d.Id == _selectedDisplayId);
        _app.OpenGridEditor(display, _selectedSpaceId);
    }

    private void OnSettingsGapChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || string.IsNullOrWhiteSpace(_selectedDisplayId)) return;
        var val = Math.Round(e.NewValue);
        SettingsGapText.Text = $"{(int)val} px";
        var current = _app.State.ResolveLayoutForWorkspace(_selectedDisplayId, _selectedSpaceId);
        _app.Core.SaveLayoutOnly(current with { CellGap = val }, _selectedDisplayId, _selectedSpaceId);
    }

    private void OnSettingsMarginChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || string.IsNullOrWhiteSpace(_selectedDisplayId)) return;
        var val = Math.Round(e.NewValue);
        SettingsMarginText.Text = $"{(int)val} px";
        var current = _app.State.ResolveLayoutForWorkspace(_selectedDisplayId, _selectedSpaceId);
        _app.Core.SaveLayoutOnly(current with { OuterMargin = val }, _selectedDisplayId, _selectedSpaceId);
    }

    private void OnExportLayoutsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export TesserGrid Layouts",
            Filter = "TesserGrid Layouts (*.json)|*.json|All Files (*.*)|*.*",
            FileName = "tessergrid-layouts.json",
            DefaultExt = ".json",
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            _app.ExportLayoutsToFile(dlg.FileName);
            MessageBox.Show(this, "Grid layouts exported successfully.", "Export Layouts", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not export layouts: {ex.Message}", "Export Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnImportLayoutsClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import TesserGrid Layouts",
            Filter = "TesserGrid Layouts (*.json)|*.json|All Files (*.*)|*.*",
            DefaultExt = ".json",
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var count = _app.ImportLayoutsFromFile(dlg.FileName);
            MessageBox.Show(this, $"Imported {count} grid layout{(count == 1 ? "" : "s")}.", "Import Layouts", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not import layouts: {ex.Message}", "Import Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnResetAllGridsClick(object sender, RoutedEventArgs e)
    {
        var res = MessageBox.Show(
            this,
            "Reset all grids to factory defaults? All custom grid layouts and per-monitor/desktop assignments will be cleared. Your General settings and Shortcuts will be kept.",
            "Reset All Grids",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (res == MessageBoxResult.Yes)
        {
            _app.ResetAllLayoutsToDefaults();
        }
    }

    // =========================================================================
    // Excluded Apps Tab
    // =========================================================================
    private void RefreshExcludedAppsTab()
    {
        PopulateRunningAppsCombo();
        ExcludedAppsListPanel.Children.Clear();

        var excluded = _app.State.Settings.ExcludedAppIdentifiers;
        if (excluded.Count == 0)
        {
            ExcludedAppsListPanel.Children.Add(new TextBlock
            {
                Text = "No excluded apps yet.",
                Opacity = 0.65,
                Margin = new Thickness(4, 12, 0, 0),
            });
            return;
        }

        foreach (var appId in excluded)
        {
            var captured = appId;
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var removeBtn = new Button { Content = "Remove", Padding = new Thickness(10, 3, 10, 3) };
            removeBtn.Click += (_, _) =>
            {
                _app.UpdateSettings(s => s with
                {
                    ExcludedAppIdentifiers = s.ExcludedAppIdentifiers
                        .Where(x => !string.Equals(x, captured, StringComparison.OrdinalIgnoreCase))
                        .ToList(),
                });
            };
            DockPanel.SetDock(removeBtn, Dock.Right);
            row.Children.Add(removeBtn);

            row.Children.Add(new TextBlock
            {
                Text = appId,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13,
            });
            ExcludedAppsListPanel.Children.Add(row);
        }
    }

    private void PopulateRunningAppsCombo()
    {
        var excludedSet = new HashSet<string>(_app.State.Settings.ExcludedAppIdentifiers, StringComparer.OrdinalIgnoreCase);
        RunningAppsCombo.Items.Clear();
        foreach (var app in _app.GetRunningExternalApps())
        {
            if (excludedSet.Contains(app.AppId)) continue;
            RunningAppsCombo.Items.Add(new RunningAppDropdownItem($"{app.DisplayName} ({app.AppId})", app.AppId));
        }
        if (RunningAppsCombo.Items.Count > 0) RunningAppsCombo.SelectedIndex = 0;
    }

    private void OnRefreshRunningAppsClick(object sender, RoutedEventArgs e) => PopulateRunningAppsCombo();

    private void OnAddRunningAppClick(object sender, RoutedEventArgs e)
    {
        if (RunningAppsCombo.SelectedItem is RunningAppDropdownItem item)
        {
            AddExcludedIdentifier(item.AppId);
        }
    }

    private void OnAddManualAppClick(object sender, RoutedEventArgs e)
    {
        var text = ManualAppTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;
        AddExcludedIdentifier(text);
        ManualAppTextBox.Clear();
    }

    private void AddExcludedIdentifier(string identifier)
    {
        var clean = identifier.Trim();
        if (string.IsNullOrEmpty(clean)) return;
        _app.UpdateSettings(s =>
        {
            if (s.ExcludedAppIdentifiers.Any(x => string.Equals(x, clean, StringComparison.OrdinalIgnoreCase)))
            {
                return s;
            }
            var next = s.ExcludedAppIdentifiers.ToList();
            next.Add(clean);
            return s with { ExcludedAppIdentifiers = next };
        });
    }

    // =========================================================================
    // About & Updates
    // =========================================================================
    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        _ = _app.CheckForUpdatesInteractiveAsync(showDialogWhenUpToDate: false);
    }

    private void UpdateStatusLabels(UpdateCheckState state)
    {
        var text = state switch
        {
            UpdateCheckState.Idle => "",
            UpdateCheckState.Checking => "Checking GitHub Releases…",
            UpdateCheckState.UpToDate up => $"Up to date (v{up.CurrentVersion})",
            UpdateCheckState.Available av => $"Update available: v{av.LatestVersion}",
            UpdateCheckState.Failed f => f.Message,
            _ => "",
        };
        GeneralUpdateStatusText.Text = text;
        AboutUpdateStatusText.Text = text;
    }

    private void OnOpenWebsiteClick(object sender, RoutedEventArgs e) => AppController.OpenUrl("https://tessergrid.app");
    private void OnOpenGitHubClick(object sender, RoutedEventArgs e) => AppController.OpenUrl("https://github.com/TesserGrid/tessergrid-windows");
    private void OnOpenReleasesClick(object sender, RoutedEventArgs e) => AppController.OpenUrl("https://github.com/TesserGrid/tessergrid-windows/releases");
    private void OnOpenIssuesClick(object sender, RoutedEventArgs e) => AppController.OpenUrl("https://github.com/TesserGrid/tessergrid-windows/issues");
}
