using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using TesserGrid.App.Native;
using TesserGrid.App.State;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Localization;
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

    private sealed record SymbolDropdownItem(string Symbol, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record WorkspaceLayoutDropdownItem(string Label, string? LayoutId)
    {
        public override string ToString() => Label;
    }

    private sealed record RuleDisplayDropdownItem(string Label, string? DisplayId)
    {
        public override string ToString() => Label;
    }

    private sealed record RuleTileDropdownItem(string Label, int TileIndex)
    {
        public override string ToString() => Label;
    }

    private static readonly IReadOnlyList<SymbolDropdownItem> SymbolOptions =
    [
        new("briefcase.fill", "Briefcase (Work)"),
        new("bubble.left.and.bubble.right.fill", "Chat (Comms)"),
        new("house.fill", "House (Personal)"),
        new("hammer.fill", "Hammer (Build)"),
        new("terminal.fill", "Terminal (Code)"),
        new("sparkles", "Sparkles (Focus)"),
        new("paintbrush.fill", "Paintbrush (Design)"),
        new("book.fill", "Book (Reading)"),
        new("music.note", "Music (Media)"),
        new("globe", "Globe (Web)"),
    ];

    private static readonly SolidColorBrush WarningBrush = Freeze(Color.FromRgb(0xB4, 0x53, 0x09));
    private static readonly SolidColorBrush ActiveGreenBrush = Freeze(Color.FromRgb(0x15, 0x80, 0x3D));
    private static readonly SolidColorBrush ActivePillBgBrush = Freeze(Color.FromRgb(0xE0, 0xEA, 0xFF));
    private static readonly SolidColorBrush ActivePillFgBrush = Freeze(Color.FromRgb(0x1D, 0x4E, 0xD8));
    private static readonly SolidColorBrush DangerRedBrush = Freeze(Color.FromRgb(0xB9, 0x1C, 0x1C));
    private static readonly SolidColorBrush CardBorderBrush = Freeze(Color.FromRgb(0xD4, 0xD8, 0xE2));
    private static readonly SolidColorBrush ChipBgBrush = Freeze(Color.FromArgb(24, 0, 0, 0));

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private readonly AppController _app;
    private bool _suppressEvents;
    private bool _refreshPending;
    private bool _suppressWorkspacesRebuild;
    private string? _selectedDisplayId;
    private string? _selectedSpaceId;
    private IReadOnlyList<RunningAppInfo> _cachedRunningApps = [];

    internal SettingsWindow(AppController app, SettingsTab initialTab)
    {
        InitializeComponent();
        _app = app;

        SourceInitialized += (_, _) => ApplyTheme();
        Loaded += (_, _) =>
        {
            SelectTab(initialTab);
            AboutVersionText.Text = $"Version {UpdateChecker.CurrentVersionString}";
            UpdateStatusLabels(_app.UpdateChecker.State);
            RefreshActiveTab(refreshRunningApps: true);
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
            SettingsTab.Workspaces => 3,
            SettingsTab.AppRules => 4,
            SettingsTab.ExcludedApps => 5,
            SettingsTab.About => 6,
            _ => 0,
        };
    }

    private void ApplyTheme()
    {
        if (SystemParameters.HighContrast)
        {
            Background = SystemColors.WindowBrush;
            Foreground = SystemColors.WindowTextBrush;
            return;
        }
        // Keep SettingsWindow in crisp native light surface so standard WPF TabControl/ComboBox/CheckBox
        // controls always have high-contrast readable text on Windows 10 & 11.
        Background = Freeze(Color.FromRgb(0xF5, 0xF6, 0xFA));
        Foreground = Freeze(Color.FromRgb(0x17, 0x1A, 0x21));
    }

    private void OnMainTabsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, MainTabs) || !IsLoaded) return;
        RefreshActiveTab(refreshRunningApps: MainTabs.SelectedIndex is 3 or 4 or 5);
    }

    private void OnAppStateChanged()
    {
        if (_refreshPending || Dispatcher.HasShutdownStarted) return;
        _refreshPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            _refreshPending = false;
            if (!IsLoaded) return;
            RefreshActiveTab(refreshRunningApps: false);
        });
    }

    private void OnUpdateStateChanged(UpdateCheckState state)
    {
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(() => UpdateStatusLabels(state));
        }
    }

    private void RefreshActiveTab(bool refreshRunningApps = false)
    {
        if (refreshRunningApps || _cachedRunningApps.Count == 0 && MainTabs.SelectedIndex is 3 or 4 or 5)
        {
            _cachedRunningApps = _app.GetRunningExternalApps();
        }

        _suppressEvents = true;
        try
        {
            switch (MainTabs.SelectedIndex)
            {
                case 0:
                    RefreshGeneralTab();
                    break;
                case 1:
                    RefreshShortcutsTab();
                    break;
                case 2:
                    RefreshGridAndSpacingTab();
                    break;
                case 3:
                    if (!_suppressWorkspacesRebuild)
                    {
                        RefreshWorkspacesTab();
                    }
                    break;
                case 4:
                    RefreshAppRulesTab();
                    break;
                case 5:
                    RefreshExcludedAppsTab();
                    break;
                case 6:
                    AboutVersionText.Text = $"Version {UpdateChecker.CurrentVersionString}";
                    break;
            }
            UpdateStatusLabels(_app.UpdateChecker.State);
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private Dictionary<string, List<string>> BuildAllShortcutConflicts()
    {
        var allEntries = new List<NamedShortcutEntry>();
        var failedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in ShortcutCatalog.AllActions)
        {
            if (_app.State.Settings.Shortcuts.TryGetValue(action, out var b))
            {
                allEntries.Add(new NamedShortcutEntry($"action:{action}", ShortcutCatalog.Metadata[action].Title, b));
            }
            if (_app.FailedShortcutActions.Contains(action)) failedIds.Add($"action:{action}");
        }
        foreach (var ws in _app.State.LogicalWorkspaces)
        {
            if (ws.Shortcut is not null)
            {
                allEntries.Add(new NamedShortcutEntry($"workspace:{ws.Id}", $"Workspace \"{ws.DisplayName}\"", ws.Shortcut));
            }
            if (_app.FailedWorkspaceShortcutIds.Contains(ws.Id)) failedIds.Add($"workspace:{ws.Id}");

            if (ws.MoveWindowShortcut is not null)
            {
                allEntries.Add(new NamedShortcutEntry($"workspace-move:{ws.Id}", $"Send to Workspace \"{ws.DisplayName}\"", ws.MoveWindowShortcut));
            }
            if (_app.FailedWorkspaceMoveShortcutIds.Contains(ws.Id)) failedIds.Add($"workspace-move:{ws.Id}");
        }
        foreach (var (spaceId, b) in _app.State.SpaceShortcuts)
        {
            var label = _app.State.CustomNameForSpace(spaceId) ?? spaceId;
            allEntries.Add(new NamedShortcutEntry($"desktop:{spaceId}", $"Desktop \"{label}\"", b));
            if (_app.FailedSpaceShortcutIds.Contains(spaceId)) failedIds.Add($"desktop:{spaceId}");
        }
        foreach (var (spaceId, b) in _app.State.SpaceMoveShortcuts)
        {
            var label = _app.State.CustomNameForSpace(spaceId) ?? spaceId;
            allEntries.Add(new NamedShortcutEntry($"desktop-move:{spaceId}", $"Move to Desktop \"{label}\"", b));
            if (_app.FailedSpaceMoveShortcutIds.Contains(spaceId)) failedIds.Add($"desktop-move:{spaceId}");
        }
        return ShortcutCatalog.FindAllConflicts(allEntries, failedIds);
    }

    // =========================================================================
    // General Tab
    // =========================================================================
    private void RefreshGeneralTab()
    {
        var s = _app.State.Settings;

        PauseCheck.IsChecked = s.IsPaused;
        EnableDragCheck.IsChecked = s.EnableDragToSnap;
        RestoreUnsnapCheck.IsChecked = s.RestoreSizeOnUnsnap;
        EdgeSnapCheck.IsChecked = s.EnableEdgeSnapping;
        AutoSpanCheck.IsChecked = s.EnableDividerAutoSpan;
        DividerThresholdSlider.Value = Math.Clamp(s.DividerSpanThreshold, 8, 48);
        DividerThresholdSlider.IsEnabled = s.EnableDividerAutoSpan;
        DividerThresholdText.Text = $"{(int)Math.Round(s.DividerSpanThreshold)} px";

        var delayMs = Math.Clamp(s.DragActivationDelayMs, 0, 500);
        DragDelaySlider.Value = delayMs;
        DragDelaySlider.IsEnabled = s.EnableDragToSnap && s.DragTrigger == DragTriggerModifier.None;
        DragDelayText.Text = $"{delayMs} ms";

        var opacityPct = Math.Clamp((int)Math.Round(s.OverlayOpacity * 100.0), 40, 100);
        OverlayOpacitySlider.Value = opacityPct;
        OverlayOpacityText.Text = $"{opacityPct}%";
        VisualFeedbackCheck.IsChecked = s.ShowVisualFeedback;
        AutomaticTilingCheck.IsChecked = s.AutomaticTiling;
        AutoRealignCheck.IsChecked = s.AutoRealignOnDisplayChange;

        LinkedResizeCheck.IsChecked = s.EnableLinkedWindowResizing;
        LinkedResizeCheck.IsEnabled = !s.LockGridLayout;
        LockGridCheck.IsChecked = s.LockGridLayout;
        LaunchAtLoginCheck.IsChecked = s.LaunchAtLogin;
        AutoUpdateCheck.IsChecked = s.CheckForUpdatesAutomatically;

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
            IsPaused = PauseCheck.IsChecked == true,
            EnableDragToSnap = EnableDragCheck.IsChecked == true,
            RestoreSizeOnUnsnap = RestoreUnsnapCheck.IsChecked == true,
            EnableEdgeSnapping = EdgeSnapCheck.IsChecked == true,
            EnableDividerAutoSpan = AutoSpanCheck.IsChecked == true,
            ShowVisualFeedback = VisualFeedbackCheck.IsChecked == true,
            AutomaticTiling = AutomaticTilingCheck.IsChecked == true,
            AutoRealignOnDisplayChange = AutoRealignCheck.IsChecked == true,
            EnableLinkedWindowResizing = LinkedResizeCheck.IsChecked == true,
            LockGridLayout = LockGridCheck.IsChecked == true,
            LaunchAtLogin = LaunchAtLoginCheck.IsChecked == true,
            CheckForUpdatesAutomatically = AutoUpdateCheck.IsChecked == true,
        });
    }

    private void OnGeneralComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        var drag = DragTriggerCombo.SelectedItem is TriggerItem ti ? ti.Value : _app.State.Settings.DragTrigger;
        var sweep = SweepModifierCombo.SelectedItem is SweepItem si ? si.Value : _app.State.Settings.SweepModifier;
        _app.UpdateSettings(s => s with { DragTrigger = drag, SweepModifier = sweep });
    }

    private void OnDragDelayChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents) return;
        var ms = Math.Clamp((int)Math.Round(e.NewValue), 0, 500);
        DragDelayText.Text = $"{ms} ms";
        _app.UpdateSettings(s => s with { DragActivationDelayMs = ms });
    }

    private void OnOverlayOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents) return;
        var pct = Math.Clamp((int)Math.Round(e.NewValue), 40, 100);
        OverlayOpacityText.Text = $"{pct}%";
        _app.UpdateSettings(s => s with { OverlayOpacity = pct / 100.0 });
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
        var allConflicts = BuildAllShortcutConflicts();
        var actionConflictCount = ShortcutCatalog.AllActions.Count(a => allConflicts.ContainsKey($"action:{a}"));

        if (actionConflictCount > 0)
        {
            ShortcutConflictBanner.Visibility = Visibility.Visible;
            ShortcutConflictText.Text = actionConflictCount == 1
                ? "1 shortcut has a conflict or could not be registered with Windows. Check the highlighted row below."
                : $"{actionConflictCount} shortcuts have conflicts or could not be registered with Windows. Check the highlighted rows below.";
        }
        else
        {
            ShortcutConflictBanner.Visibility = Visibility.Collapsed;
        }

        foreach (var category in ShortcutCatalog.AllCategories)
        {
            ShortcutsListPanel.Children.Add(new TextBlock
            {
                Text = TesserGridStrings.T(ShortcutCatalog.CategoryLabels[category]),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, ShortcutsListPanel.Children.Count == 0 ? 0 : 14, 0, 6),
            });

            foreach (var action in ShortcutCatalog.AllActions)
            {
                var meta = ShortcutCatalog.Metadata[action];
                if (meta.Category != category) continue;

                var localizedTitle = TesserGridStrings.T(meta.Title);
                var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var titleText = new TextBlock
                {
                    Text = localizedTitle,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 13,
                };
                Grid.SetColumn(titleText, 0);
                row.Children.Add(titleText);

                if (allConflicts.TryGetValue($"action:{action}", out var reasons))
                {
                    var warn = new TextBlock
                    {
                        Text = "⚠",
                        Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : WarningBrush,
                        FontSize = 14,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 8, 0),
                        ToolTip = string.Join("\n", reasons),
                    };
                    AutomationProperties.SetName(warn, $"Shortcut conflict: {string.Join("; ", reasons)}");
                    Grid.SetColumn(warn, 1);
                    row.Children.Add(warn);
                }

                var capturedAction = action;
                var recorder = new ShortcutRecorderControl
                {
                    Binding = bindings.TryGetValue(action, out var b) ? b : null,
                };
                AutomationProperties.SetName(recorder, $"{meta.Title} shortcut");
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
                    ToolTip = $"Clear shortcut for {meta.Title}",
                };
                AutomationProperties.SetName(clearBtn, $"Clear shortcut for {meta.Title}");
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
            var customName = _app.State.CustomNameForSpace(ws.Id);
            var labelName = customName ?? ws.Name;
            var flags = new List<string>();
            if (!string.IsNullOrEmpty(customName) && !string.Equals(customName, ws.Name, StringComparison.Ordinal))
            {
                flags.Add(ws.Name);
            }
            if (ws.IsCurrent) flags.Add("Active");
            if (hasOverride) flags.Add("Custom");
            var displayLabel = flags.Count > 0 ? $"{labelName} ({string.Join(" • ", flags)})" : labelName;
            var item = new WorkspaceDropdownItem(displayLabel, ws.Id);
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
            RefreshActiveTab();
        }
    }

    private void OnGridWorkspaceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (GridWorkspaceCombo.SelectedItem is WorkspaceDropdownItem item)
        {
            _selectedSpaceId = item.SpaceId;
            RefreshActiveTab();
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
    // Workspaces Tab (App Workspaces + Virtual Desktops)
    // =========================================================================
    private void OnShowWorkspaceNameChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        var show = ShowWorkspaceNameCheck.IsChecked == true;
        _app.UpdateSettings(s => s with { ShowWorkspaceNameInMenuBar = show });
    }

    private void OnWorkspaceBehaviorChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        _app.UpdateSettings(s => s with
        {
            FollowWindowToDesktop = FollowWindowToDesktopCheck.IsChecked == true,
            RealignWindowOnDesktopMove = RealignWindowOnDesktopMoveCheck.IsChecked == true,
        });
    }

    private void RefreshWorkspacesTab()
    {
        ShowWorkspaceNameCheck.IsChecked = _app.State.Settings.ShowWorkspaceNameInMenuBar;
        FollowWindowToDesktopCheck.IsChecked = _app.State.Settings.FollowWindowToDesktop;
        RealignWindowOnDesktopMoveCheck.IsChecked = _app.State.Settings.RealignWindowOnDesktopMove;

        var runningApps = _cachedRunningApps;
        var activeLogicalId = _app.State.ActiveLogicalWorkspaceId;
        var allConflicts = BuildAllShortcutConflicts();
        var anyWorkspaceConflict = _app.State.LogicalWorkspaces.Any(w =>
            allConflicts.ContainsKey($"workspace:{w.Id}") ||
            _app.FailedWorkspaceShortcutIds.Contains(w.Id) ||
            allConflicts.ContainsKey($"workspace-move:{w.Id}") ||
            _app.FailedWorkspaceMoveShortcutIds.Contains(w.Id));
        WorkspaceShortcutConflictBanner.Visibility = anyWorkspaceConflict ? Visibility.Visible : Visibility.Collapsed;

        // App Workspaces section
        AppWorkspacesPanel.Children.Clear();
        if (_app.State.LogicalWorkspaces.Count == 0)
        {
            AppWorkspacesPanel.Children.Add(new TextBlock
            {
                Text = "Create named App Workspaces (like Work, Comms, or Personal) with a grid layout, optional pinned apps, and a 1-keystroke shortcut like Alt+W.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.78,
                Margin = new Thickness(0, 0, 0, 10),
            });

            var starterRow = new StackPanel { Orientation = Orientation.Horizontal };
            var activeLayoutId = _app.Core.ActiveLayoutForDisplay(
                _app.Core.ResolveActiveDisplay()?.Id ?? "primary").Id;

            var addWorkBtn = new Button
            {
                Content = "Add “Work” (Alt+W)",
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 8, 0),
                FontWeight = FontWeights.SemiBold,
            };
            addWorkBtn.Click += (_, _) => _app.CreateLogicalWorkspace(
                name: "Work",
                symbolName: "briefcase.fill",
                layoutId: activeLayoutId,
                shortcut: new ShortcutBinding("w", new ShortcutModifiers(Alt: true)));

            var addCommsBtn = new Button
            {
                Content = "Add “Comms” (Alt+C)",
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 8, 0),
            };
            addCommsBtn.Click += (_, _) => _app.CreateLogicalWorkspace(
                name: "Comms",
                symbolName: "bubble.left.and.bubble.right.fill",
                layoutId: activeLayoutId,
                shortcut: new ShortcutBinding("c", new ShortcutModifiers(Alt: true)));

            var addBlankBtn = new Button
            {
                Content = "Blank Workspace",
                Padding = new Thickness(12, 5, 12, 5),
            };
            addBlankBtn.Click += (_, _) => _app.CreateLogicalWorkspace(name: "New Workspace");

            starterRow.Children.Add(addWorkBtn);
            starterRow.Children.Add(addCommsBtn);
            starterRow.Children.Add(addBlankBtn);
            AppWorkspacesPanel.Children.Add(starterRow);
        }
        else
        {
            foreach (var workspace in _app.State.LogicalWorkspaces)
            {
                AppWorkspacesPanel.Children.Add(
                    BuildLogicalWorkspaceCard(workspace, activeLogicalId, runningApps, allConflicts));
            }

            var footerRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var newBtn = new Button
            {
                Content = "+ New App Workspace",
                Padding = new Thickness(12, 5, 12, 5),
            };
            newBtn.Click += (_, _) =>
            {
                var currentLayoutId = _app.Core.ActiveLayoutForDisplay(
                    _app.Core.ResolveActiveDisplay()?.Id ?? "primary").Id;
                _app.CreateLogicalWorkspace(
                    name: $"Workspace {_app.State.LogicalWorkspaces.Count + 1}",
                    layoutId: currentLayoutId);
            };
            DockPanel.SetDock(newBtn, Dock.Left);
            footerRow.Children.Add(newBtn);

            if (!string.IsNullOrWhiteSpace(activeLogicalId))
            {
                var clearActiveBtn = new Button
                {
                    Content = "Clear Active",
                    Padding = new Thickness(10, 4, 10, 4),
                    HorizontalAlignment = HorizontalAlignment.Right,
                };
                clearActiveBtn.Click += (_, _) => _app.ClearActiveLogicalWorkspace();
                DockPanel.SetDock(clearActiveBtn, Dock.Right);
                footerRow.Children.Add(clearActiveBtn);
            }

            AppWorkspacesPanel.Children.Add(footerRow);
        }

        // Virtual Desktops section
        DesktopsListPanel.Children.Clear();
        var desktops = _app.GetWorkspaces();
        var anyDesktopConflict = desktops.Any(d =>
            allConflicts.ContainsKey($"desktop:{d.Id}") ||
            _app.FailedSpaceShortcutIds.Contains(d.Id) ||
            allConflicts.ContainsKey($"desktop-move:{d.Id}") ||
            _app.FailedSpaceMoveShortcutIds.Contains(d.Id));
        DesktopShortcutConflictBanner.Visibility = anyDesktopConflict ? Visibility.Visible : Visibility.Collapsed;

        if (desktops.Count == 0)
        {
            DesktopsListPanel.Children.Add(new TextBlock
            {
                Text = "No Windows Virtual Desktops detected.",
                Opacity = 0.65,
            });
            return;
        }

        foreach (var desktop in desktops)
        {
            var capturedId = desktop.Id;
            var capturedDefaultName = desktop.Name;
            var customName = _app.State.CustomNameForSpace(desktop.Id) ?? string.Empty;
            var binding = _app.State.ShortcutForSpace(desktop.Id);
            var moveBinding = _app.State.MoveShortcutForSpace(desktop.Id);
            var hasConflict = allConflicts.TryGetValue($"desktop:{desktop.Id}", out var conflictReasons) ||
                              _app.FailedSpaceShortcutIds.Contains(desktop.Id);
            var hasMoveConflict = allConflicts.TryGetValue($"desktop-move:{desktop.Id}", out var moveConflictReasons) ||
                                  _app.FailedSpaceMoveShortcutIds.Contains(desktop.Id);

            var cardStack = new StackPanel();

            var topRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var labelStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            labelStack.Children.Add(new TextBlock
            {
                Text = desktop.Name,
                FontWeight = desktop.IsCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (desktop.IsCurrent)
            {
                labelStack.Children.Add(new Border
                {
                    Background = SystemParameters.HighContrast ? SystemColors.HighlightBrush : ActivePillBgBrush,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(6, 0, 0, 0),
                    Child = new TextBlock
                    {
                        Text = "Active",
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : ActivePillFgBrush,
                    },
                });
            }
            Grid.SetColumn(labelStack, 0);
            topRow.Children.Add(labelStack);

            var nameBox = new TextBox
            {
                Text = customName,
                Height = 28,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = $"Custom name for {desktop.Name} (press Enter or leave field to save)",
            };
            AutomationProperties.SetName(nameBox, $"Custom name for {desktop.Name}");

            var resetNameBtn = new Button
            {
                Content = "↺",
                Width = 26,
                Height = 28,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = $"Reset to {capturedDefaultName}",
                IsEnabled = !string.IsNullOrEmpty(customName),
            };
            AutomationProperties.SetName(resetNameBtn, $"Reset name for {capturedDefaultName}");

            void CommitDesktopName(bool allowRebuild)
            {
                if (_suppressEvents) return;
                if (!allowRebuild) _suppressWorkspacesRebuild = true;
                try
                {
                    if (_app.SetCustomSpaceName(capturedId, nameBox.Text))
                    {
                        resetNameBtn.IsEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);
                    }
                }
                finally
                {
                    if (!allowRebuild) _suppressWorkspacesRebuild = false;
                }
            }
            nameBox.LostFocus += (_, _) => CommitDesktopName(allowRebuild: false);
            nameBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    CommitDesktopName(allowRebuild: true);
                    e.Handled = true;
                }
            };
            Grid.SetColumn(nameBox, 1);
            topRow.Children.Add(nameBox);

            resetNameBtn.Click += (_, _) => _app.SetCustomSpaceName(capturedId, null);
            Grid.SetColumn(resetNameBtn, 2);
            topRow.Children.Add(resetNameBtn);

            var switchDesktopBtn = new Button
            {
                Content = "Switch",
                Height = 28,
                Padding = new Thickness(8, 2, 8, 2),
                IsEnabled = !desktop.IsCurrent,
            };
            AutomationProperties.SetName(switchDesktopBtn, $"Switch to {capturedDefaultName}");
            switchDesktopBtn.Click += (_, _) => _app.SwitchToDesktopWorkspace(capturedId, showFeedback: true);
            Grid.SetColumn(switchDesktopBtn, 3);
            topRow.Children.Add(switchDesktopBtn);
            cardStack.Children.Add(topRow);

            var shortcutRow = new StackPanel { Orientation = Orientation.Horizontal };
            shortcutRow.Children.Add(new TextBlock
            {
                Text = "Switch:",
                FontSize = 12,
                Opacity = 0.78,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            });

            if (hasConflict)
            {
                var conflictTip = conflictReasons is { Count: > 0 }
                    ? string.Join("\n", conflictReasons)
                    : "Shortcut conflict with Windows or another app.";
                var warn = new TextBlock
                {
                    Text = "⚠",
                    Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : WarningBrush,
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 4, 0),
                    ToolTip = conflictTip,
                };
                AutomationProperties.SetName(warn, $"Shortcut conflict for {capturedDefaultName}: {conflictTip}");
                shortcutRow.Children.Add(warn);
            }

            var recorder = new ShortcutRecorderControl { Binding = binding };
            AutomationProperties.SetName(recorder, $"Switch shortcut for {capturedDefaultName}");
            recorder.RecordingStateChanged += recording => _app.SetHotkeysPaused(recording);
            recorder.BindingChanged += next => _app.SetSpaceShortcut(capturedId, next);
            shortcutRow.Children.Add(recorder);

            var clearScBtn = new Button
            {
                Content = "×",
                Width = 26,
                Height = 28,
                Margin = new Thickness(4, 0, 14, 0),
                ToolTip = $"Clear switch shortcut for {capturedDefaultName}",
            };
            AutomationProperties.SetName(clearScBtn, $"Clear switch shortcut for {capturedDefaultName}");
            clearScBtn.Click += (_, _) => _app.SetSpaceShortcut(capturedId, null);
            shortcutRow.Children.Add(clearScBtn);

            shortcutRow.Children.Add(new TextBlock
            {
                Text = "Move Window:",
                FontSize = 12,
                Opacity = 0.78,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            });

            if (hasMoveConflict)
            {
                var conflictTip = moveConflictReasons is { Count: > 0 }
                    ? string.Join("\n", moveConflictReasons)
                    : "Shortcut conflict with Windows or another app.";
                var warn = new TextBlock
                {
                    Text = "⚠",
                    Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : WarningBrush,
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 4, 0),
                    ToolTip = conflictTip,
                };
                AutomationProperties.SetName(warn, $"Move shortcut conflict for {capturedDefaultName}: {conflictTip}");
                shortcutRow.Children.Add(warn);
            }

            var moveRecorder = new ShortcutRecorderControl { Binding = moveBinding };
            AutomationProperties.SetName(moveRecorder, $"Move window shortcut for {capturedDefaultName}");
            moveRecorder.RecordingStateChanged += recording => _app.SetHotkeysPaused(recording);
            moveRecorder.BindingChanged += next => _app.SetSpaceMoveShortcut(capturedId, next);
            shortcutRow.Children.Add(moveRecorder);

            var clearMoveBtn = new Button
            {
                Content = "×",
                Width = 26,
                Height = 28,
                Margin = new Thickness(4, 0, 0, 0),
                ToolTip = $"Clear move window shortcut for {capturedDefaultName}",
            };
            AutomationProperties.SetName(clearMoveBtn, $"Clear move window shortcut for {capturedDefaultName}");
            clearMoveBtn.Click += (_, _) => _app.SetSpaceMoveShortcut(capturedId, null);
            shortcutRow.Children.Add(clearMoveBtn);

            cardStack.Children.Add(shortcutRow);

            DesktopsListPanel.Children.Add(new Border
            {
                BorderBrush = SystemParameters.HighContrast ? SystemColors.ControlDarkBrush : CardBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.White,
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Child = cardStack,
            });
        }
    }

    private Border BuildLogicalWorkspaceCard(
        LogicalWorkspace workspace,
        string? activeLogicalId,
        IReadOnlyList<RunningAppInfo> runningApps,
        Dictionary<string, List<string>> allConflicts)
    {
        var captured = workspace;
        var wsName = workspace.DisplayName;
        var isActive = string.Equals(activeLogicalId, workspace.Id, StringComparison.Ordinal);
        var hasConflict = allConflicts.TryGetValue($"workspace:{workspace.Id}", out var conflictReasons) ||
                          _app.FailedWorkspaceShortcutIds.Contains(workspace.Id);
        var hasMoveConflict = allConflicts.TryGetValue($"workspace-move:{workspace.Id}", out var moveConflictReasons) ||
                              _app.FailedWorkspaceMoveShortcutIds.Contains(workspace.Id);

        var stack = new StackPanel();

        // Row 1: Symbol + Name + Active/Switch + Delete
        var topRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(145) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var symbolCombo = new ComboBox { Height = 28, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(symbolCombo, $"Icon for {wsName}");
        foreach (var opt in SymbolOptions)
        {
            symbolCombo.Items.Add(opt);
            if (string.Equals(opt.Symbol, workspace.SymbolName, StringComparison.Ordinal))
            {
                symbolCombo.SelectedItem = opt;
            }
        }
        if (symbolCombo.SelectedItem is null && symbolCombo.Items.Count > 0) symbolCombo.SelectedIndex = 0;
        symbolCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            if (symbolCombo.SelectedItem is SymbolDropdownItem chosen)
            {
                captured = captured with { SymbolName = chosen.Symbol };
                _app.UpdateLogicalWorkspace(captured);
            }
        };
        Grid.SetColumn(symbolCombo, 0);
        topRow.Children.Add(symbolCombo);

        var nameBox = new TextBox
        {
            Text = workspace.Name,
            Height = 28,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        AutomationProperties.SetName(nameBox, $"Workspace name for {wsName}");
        void CommitName(bool allowRebuild)
        {
            if (_suppressEvents) return;
            if (!string.Equals(nameBox.Text, captured.Name, StringComparison.Ordinal))
            {
                if (!allowRebuild) _suppressWorkspacesRebuild = true;
                try
                {
                    captured = captured with { Name = nameBox.Text };
                    _app.UpdateLogicalWorkspace(captured);
                }
                finally
                {
                    if (!allowRebuild) _suppressWorkspacesRebuild = false;
                }
            }
        }
        nameBox.LostFocus += (_, _) => CommitName(allowRebuild: false);
        nameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitName(allowRebuild: true);
                e.Handled = true;
            }
        };
        Grid.SetColumn(nameBox, 1);
        topRow.Children.Add(nameBox);

        if (isActive)
        {
            var badge = new TextBlock
            {
                Text = "✓ Active",
                Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : ActiveGreenBrush,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 10, 0),
            };
            Grid.SetColumn(badge, 2);
            topRow.Children.Add(badge);
        }
        else
        {
            var switchBtn = new Button
            {
                Content = "Switch",
                Height = 28,
                Padding = new Thickness(10, 2, 10, 2),
                Margin = new Thickness(0, 0, 6, 0),
            };
            AutomationProperties.SetName(switchBtn, $"Switch to workspace {wsName}");
            switchBtn.Click += (_, _) => _app.ActivateLogicalWorkspace(captured.Id, showFeedback: true);
            Grid.SetColumn(switchBtn, 2);
            topRow.Children.Add(switchBtn);
        }

        var delBtn = new Button
        {
            Content = "Delete",
            Height = 28,
            Padding = new Thickness(8, 2, 8, 2),
            Foreground = SystemParameters.HighContrast ? SystemColors.ControlTextBrush : DangerRedBrush,
        };
        AutomationProperties.SetName(delBtn, $"Delete workspace {wsName}");
        delBtn.Click += (_, _) =>
        {
            var res = MessageBox.Show(
                this,
                $"Delete App Workspace “{captured.DisplayName}”? Your apps and grid layouts will not be affected.",
                "Delete App Workspace",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (res == MessageBoxResult.Yes)
            {
                _app.DeleteLogicalWorkspace(captured.Id);
            }
        };
        Grid.SetColumn(delBtn, 3);
        topRow.Children.Add(delBtn);
        stack.Children.Add(topRow);

        // Row 2: Grid layout picker + Shortcut recorder
        var midRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        midRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        midRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        midRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        midRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        midRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var gridLbl = new TextBlock
        {
            Text = "Grid:",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        Grid.SetColumn(gridLbl, 0);
        midRow.Children.Add(gridLbl);

        var layoutCombo = new ComboBox { Width = 240, Height = 28, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(layoutCombo, $"Grid layout for {wsName}");
        var keepItem = new WorkspaceLayoutDropdownItem("Keep Current Grid", null);
        layoutCombo.Items.Add(keepItem);
        WorkspaceLayoutDropdownItem selectedLayoutItem = keepItem;
        foreach (var l in _app.State.Layouts)
        {
            var item = new WorkspaceLayoutDropdownItem($"{l.Name} ({l.SummaryLabel})", l.Id);
            layoutCombo.Items.Add(item);
            if (string.Equals(workspace.LayoutId, l.Id, StringComparison.Ordinal))
            {
                selectedLayoutItem = item;
            }
        }
        layoutCombo.SelectedItem = selectedLayoutItem;
        layoutCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            if (layoutCombo.SelectedItem is WorkspaceLayoutDropdownItem chosen)
            {
                captured = captured with { LayoutId = chosen.LayoutId };
                _app.UpdateLogicalWorkspace(captured);
            }
        };
        Grid.SetColumn(layoutCombo, 1);
        midRow.Children.Add(layoutCombo);

        if (hasConflict)
        {
            var conflictTip = conflictReasons is { Count: > 0 }
                ? string.Join("\n", conflictReasons)
                : "Shortcut conflict with Windows or another app.";
            var warn = new TextBlock
            {
                Text = "⚠",
                Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : WarningBrush,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = conflictTip,
            };
            AutomationProperties.SetName(warn, $"Shortcut conflict for {wsName}: {conflictTip}");
            Grid.SetColumn(warn, 2);
            midRow.Children.Add(warn);
        }

        var recorder = new ShortcutRecorderControl { Binding = workspace.Shortcut };
        AutomationProperties.SetName(recorder, $"Shortcut for workspace {wsName}");
        recorder.RecordingStateChanged += recording => _app.SetHotkeysPaused(recording);
        recorder.BindingChanged += next => _app.SetLogicalWorkspaceShortcut(captured.Id, next);
        Grid.SetColumn(recorder, 3);
        midRow.Children.Add(recorder);

        var clearScBtn = new Button
        {
            Content = "×",
            Width = 26,
            Height = 28,
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = $"Clear shortcut for {wsName}",
        };
        AutomationProperties.SetName(clearScBtn, $"Clear shortcut for {wsName}");
        clearScBtn.Click += (_, _) => _app.SetLogicalWorkspaceShortcut(captured.Id, null);
        Grid.SetColumn(clearScBtn, 4);
        midRow.Children.Add(clearScBtn);
        stack.Children.Add(midRow);

        // Row 2b: Send App shortcut recorder
        var sendRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 8) };
        sendRow.Children.Add(new TextBlock
        {
            Text = "Send Front App Shortcut:",
            FontSize = 12,
            Opacity = 0.78,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        });
        if (hasMoveConflict)
        {
            var conflictTip = moveConflictReasons is { Count: > 0 }
                ? string.Join("\n", moveConflictReasons)
                : "Shortcut conflict with Windows or another app.";
            var warn = new TextBlock
            {
                Text = "⚠",
                Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : WarningBrush,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = conflictTip,
            };
            AutomationProperties.SetName(warn, $"Send app shortcut conflict for {wsName}: {conflictTip}");
            sendRow.Children.Add(warn);
        }
        var sendRecorder = new ShortcutRecorderControl { Binding = workspace.MoveWindowShortcut };
        AutomationProperties.SetName(sendRecorder, $"Send app shortcut for workspace {wsName}");
        sendRecorder.RecordingStateChanged += recording => _app.SetHotkeysPaused(recording);
        sendRecorder.BindingChanged += next => _app.SetLogicalWorkspaceMoveShortcut(captured.Id, next);
        sendRow.Children.Add(sendRecorder);

        var clearSendBtn = new Button
        {
            Content = "×",
            Width = 26,
            Height = 28,
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = $"Clear send app shortcut for {wsName}",
        };
        AutomationProperties.SetName(clearSendBtn, $"Clear send app shortcut for {wsName}");
        clearSendBtn.Click += (_, _) => _app.SetLogicalWorkspaceMoveShortcut(captured.Id, null);
        sendRow.Children.Add(clearSendBtn);
        stack.Children.Add(sendRow);

        // Row 3: Assign running app / manual process + Hide other apps toggle
        var appRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        var assignedSet = new HashSet<string>(workspace.AssignedAppIdentifiers, StringComparer.OrdinalIgnoreCase);
        var availableApps = runningApps.Where(a => !assignedSet.Contains(a.AppId)).ToList();

        if (availableApps.Count > 0)
        {
            var appCombo = new ComboBox { Width = 190, Height = 26, Margin = new Thickness(0, 0, 6, 0) };
            AutomationProperties.SetName(appCombo, $"Running app to assign to {wsName}");
            foreach (var app in availableApps)
            {
                appCombo.Items.Add(new RunningAppDropdownItem($"{app.DisplayName} ({app.AppId})", app.AppId));
            }
            appCombo.SelectedIndex = 0;

            var assignBtn = new Button
            {
                Content = "Assign App",
                Height = 26,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 10, 0),
            };
            AutomationProperties.SetName(assignBtn, $"Assign selected running app to {wsName}");
            assignBtn.Click += (_, _) =>
            {
                if (appCombo.SelectedItem is RunningAppDropdownItem item)
                {
                    var nextApps = captured.AssignedAppIdentifiers.ToList();
                    nextApps.Add(item.AppId);
                    _app.UpdateLogicalWorkspace(captured with { AssignedAppIdentifiers = nextApps });
                }
            };
            appRow.Children.Add(appCombo);
            appRow.Children.Add(assignBtn);
        }

        var manualAppBox = new TextBox
        {
            Width = 140,
            Height = 26,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "Pin an app by executable name (e.g. code.exe)",
        };
        AutomationProperties.SetName(manualAppBox, $"Executable name to pin to {wsName}");
        void PinManualApp()
        {
            var id = manualAppBox.Text.Trim();
            if (string.IsNullOrEmpty(id)) return;
            var nextApps = captured.AssignedAppIdentifiers.ToList();
            nextApps.Add(id);
            _app.UpdateLogicalWorkspace(captured with { AssignedAppIdentifiers = nextApps });
        }
        manualAppBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                PinManualApp();
                e.Handled = true;
            }
        };
        var pinBtn = new Button
        {
            Content = "Pin",
            Height = 26,
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(0, 0, 12, 0),
        };
        AutomationProperties.SetName(pinBtn, $"Pin app to {wsName}");
        pinBtn.Click += (_, _) => PinManualApp();
        appRow.Children.Add(manualAppBox);
        appRow.Children.Add(pinBtn);

        if (workspace.AssignedAppIdentifiers.Count > 0)
        {
            var hideOthersCheck = new CheckBox
            {
                Content = "Hide other apps on switch",
                IsChecked = workspace.HideOtherApps,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12,
            };
            AutomationProperties.SetName(hideOthersCheck, $"Hide other apps when switching to {wsName}");
            hideOthersCheck.Checked += (_, _) =>
            {
                if (!_suppressEvents)
                {
                    captured = captured with { HideOtherApps = true };
                    _app.UpdateLogicalWorkspace(captured);
                }
            };
            hideOthersCheck.Unchecked += (_, _) =>
            {
                if (!_suppressEvents)
                {
                    captured = captured with { HideOtherApps = false };
                    _app.UpdateLogicalWorkspace(captured);
                }
            };
            appRow.Children.Add(hideOthersCheck);
        }
        else
        {
            appRow.Children.Add(new TextBlock
            {
                Text = "Layout-only workspace",
                Opacity = 0.72,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        stack.Children.Add(appRow);

        // Row 4: Assigned app chips
        if (workspace.AssignedAppIdentifiers.Count > 0)
        {
            var chips = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            foreach (var appId in workspace.AssignedAppIdentifiers)
            {
                var capturedAppId = appId;
                var appTitle = runningApps.FirstOrDefault(a =>
                    string.Equals(a.AppId, appId, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? appId;

                var chipContent = new StackPanel { Orientation = Orientation.Horizontal };
                chipContent.Children.Add(new TextBlock
                {
                    Text = appTitle,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                });
                var removeChipBtn = new Button
                {
                    Content = "×",
                    FontSize = 10.5,
                    Padding = new Thickness(4, 0, 4, 0),
                    BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent,
                    ToolTip = $"Remove {appTitle} from {wsName}",
                };
                AutomationProperties.SetName(removeChipBtn, $"Remove {appTitle} from {wsName}");
                removeChipBtn.Click += (_, _) =>
                {
                    var nextApps = captured.AssignedAppIdentifiers
                        .Where(x => !string.Equals(x, capturedAppId, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    _app.UpdateLogicalWorkspace(captured with { AssignedAppIdentifiers = nextApps });
                };
                chipContent.Children.Add(removeChipBtn);

                chips.Children.Add(new Border
                {
                    Background = SystemParameters.HighContrast ? SystemColors.ControlBrush : ChipBgBrush,
                    BorderBrush = SystemParameters.HighContrast ? SystemColors.ControlDarkBrush : Brushes.Transparent,
                    BorderThickness = new Thickness(SystemParameters.HighContrast ? 1 : 0),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8, 2, 4, 2),
                    Margin = new Thickness(0, 0, 6, 4),
                    Child = chipContent,
                });
            }
            stack.Children.Add(chips);
        }

        return new Border
        {
            BorderBrush = SystemParameters.HighContrast ? SystemColors.ControlDarkBrush : CardBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.White,
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 10),
            Child = stack,
        };
    }

    // =========================================================================
    // App Rules Tab
    // =========================================================================
    private void RefreshAppRulesTab()
    {
        PopulateRuleDropdowns(forceRefreshApps: false);
        WindowRulesListPanel.Children.Clear();

        var rules = _app.State.WindowRules;
        if (rules.Count == 0)
        {
            WindowRulesListPanel.Children.Add(new TextBlock
            {
                Text = "No auto-snap rules configured yet. Add a rule above to automatically snap new windows from an app to a tile.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.72,
                Margin = new Thickness(4, 12, 0, 0),
            });
            return;
        }

        var displays = _app.GetDisplays();
        foreach (var rule in rules)
        {
            var captured = rule;
            var layoutName = string.IsNullOrWhiteSpace(rule.LayoutId)
                ? "Active Grid"
                : _app.State.Layouts.FirstOrDefault(l => string.Equals(l.Id, rule.LayoutId, StringComparison.Ordinal))?.Name ?? "Active Grid";
            var displayName = string.IsNullOrWhiteSpace(rule.DisplayId)
                ? "Window’s Monitor"
                : displays.FirstOrDefault(d => string.Equals(d.Id, rule.DisplayId, StringComparison.Ordinal)) is { } matchedDisplay
                    ? DisplayHelpers.DisambiguatedDisplayName(matchedDisplay, displays)
                    : rule.DisplayId;
            var titlePart = string.IsNullOrWhiteSpace(rule.WindowTitleContains)
                ? ""
                : $" · title contains “{rule.WindowTitleContains}”";

            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var delBtn = new Button
            {
                Content = "Delete",
                Padding = new Thickness(10, 3, 10, 3),
                Foreground = SystemParameters.HighContrast ? SystemColors.ControlTextBrush : DangerRedBrush,
            };
            AutomationProperties.SetName(delBtn, $"Delete rule for {rule.AppIdentifier}");
            delBtn.Click += (_, _) => _app.DeleteWindowRule(captured.Id);
            DockPanel.SetDock(delBtn, Dock.Right);
            row.Children.Add(delBtn);

            var enabledCheck = new CheckBox
            {
                IsChecked = rule.IsEnabled,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
            };
            AutomationProperties.SetName(enabledCheck, $"Enable rule for {rule.AppIdentifier}");
            enabledCheck.Checked += (_, _) =>
            {
                if (!_suppressEvents) _app.UpdateWindowRule(captured with { IsEnabled = true });
            };
            enabledCheck.Unchecked += (_, _) =>
            {
                if (!_suppressEvents) _app.UpdateWindowRule(captured with { IsEnabled = false });
            };
            DockPanel.SetDock(enabledCheck, Dock.Left);
            row.Children.Add(enabledCheck);

            var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            infoStack.Children.Add(new TextBlock
            {
                Text = $"{rule.AppIdentifier}{titlePart}",
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
            });
            infoStack.Children.Add(new TextBlock
            {
                Text = $"Tile {rule.TileIndex} · {layoutName} · {displayName}",
                FontSize = 11.5,
                Opacity = 0.75,
            });
            row.Children.Add(infoStack);

            WindowRulesListPanel.Children.Add(new Border
            {
                BorderBrush = SystemParameters.HighContrast ? SystemColors.ControlDarkBrush : CardBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : Brushes.White,
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 6),
                Child = row,
            });
        }
    }

    private void PopulateRuleDropdowns(bool forceRefreshApps)
    {
        if (forceRefreshApps || _cachedRunningApps.Count == 0)
        {
            _cachedRunningApps = _app.GetRunningExternalApps();
        }

        var prevAppId = (RuleRunningAppCombo.SelectedItem as RunningAppDropdownItem)?.AppId;
        RuleRunningAppCombo.Items.Clear();
        RuleRunningAppCombo.Items.Add(new RunningAppDropdownItem("Select running app…", string.Empty));
        foreach (var app in _cachedRunningApps)
        {
            RuleRunningAppCombo.Items.Add(new RunningAppDropdownItem($"{app.DisplayName} ({app.AppId})", app.AppId));
        }
        var matchedApp = RuleRunningAppCombo.Items.OfType<RunningAppDropdownItem>()
            .FirstOrDefault(i => !string.IsNullOrEmpty(prevAppId) && string.Equals(i.AppId, prevAppId, StringComparison.OrdinalIgnoreCase));
        RuleRunningAppCombo.SelectedItem = matchedApp ?? RuleRunningAppCombo.Items[0];

        if (RuleTileCombo.Items.Count == 0)
        {
            for (var i = 1; i <= 36; i++)
            {
                RuleTileCombo.Items.Add(new RuleTileDropdownItem($"Tile {i}", i));
            }
            RuleTileCombo.SelectedIndex = 0;
        }

        var prevLayoutId = (RuleLayoutCombo.SelectedItem as WorkspaceLayoutDropdownItem)?.LayoutId;
        RuleLayoutCombo.Items.Clear();
        var activeGridItem = new WorkspaceLayoutDropdownItem("Active Grid", null);
        RuleLayoutCombo.Items.Add(activeGridItem);
        WorkspaceLayoutDropdownItem selectedLayout = activeGridItem;
        foreach (var l in _app.State.Layouts)
        {
            var item = new WorkspaceLayoutDropdownItem($"{l.Name} ({l.SummaryLabel})", l.Id);
            RuleLayoutCombo.Items.Add(item);
            if (string.Equals(prevLayoutId, l.Id, StringComparison.Ordinal)) selectedLayout = item;
        }
        RuleLayoutCombo.SelectedItem = selectedLayout;

        var prevDisplayId = (RuleDisplayCombo.SelectedItem as RuleDisplayDropdownItem)?.DisplayId;
        RuleDisplayCombo.Items.Clear();
        var activeDisplayItem = new RuleDisplayDropdownItem("Window’s Monitor", null);
        RuleDisplayCombo.Items.Add(activeDisplayItem);
        RuleDisplayDropdownItem selectedDisplay = activeDisplayItem;
        var displays = _app.GetDisplays();
        foreach (var d in displays)
        {
            var item = new RuleDisplayDropdownItem(
                DisplayHelpers.DisambiguatedDisplayName(d, displays) + (d.IsPrimary ? " (Primary)" : ""),
                d.Id);
            RuleDisplayCombo.Items.Add(item);
            if (string.Equals(prevDisplayId, d.Id, StringComparison.Ordinal)) selectedDisplay = item;
        }
        RuleDisplayCombo.SelectedItem = selectedDisplay;
    }

    private void OnRefreshRuleAppsClick(object sender, RoutedEventArgs e)
    {
        _suppressEvents = true;
        try
        {
            PopulateRuleDropdowns(forceRefreshApps: true);
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void OnRuleRunningAppChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (RuleRunningAppCombo.SelectedItem is RunningAppDropdownItem item && !string.IsNullOrEmpty(item.AppId))
        {
            RuleAppTextBox.Text = item.AppId;
        }
    }

    private void OnAddWindowRuleClick(object sender, RoutedEventArgs e)
    {
        var appId = RuleAppTextBox.Text.Trim();
        if (string.IsNullOrEmpty(appId) &&
            RuleRunningAppCombo.SelectedItem is RunningAppDropdownItem selected &&
            !string.IsNullOrEmpty(selected.AppId))
        {
            appId = selected.AppId;
        }
        if (string.IsNullOrEmpty(appId))
        {
            MessageBox.Show(this, "Choose a running app or enter an executable name (e.g. code.exe).", "Add App Rule", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var tileIndex = RuleTileCombo.SelectedItem is RuleTileDropdownItem ti ? ti.TileIndex : 1;
        var layoutId = (RuleLayoutCombo.SelectedItem as WorkspaceLayoutDropdownItem)?.LayoutId;
        var displayId = (RuleDisplayCombo.SelectedItem as RuleDisplayDropdownItem)?.DisplayId;
        var titleFilter = string.IsNullOrWhiteSpace(RuleTitleTextBox.Text) ? null : RuleTitleTextBox.Text.Trim();

        _app.CreateWindowRule(appId, titleFilter, tileIndex, layoutId, displayId, isEnabled: true);
        RuleAppTextBox.Clear();
        RuleTitleTextBox.Clear();
    }

    // =========================================================================
    // Excluded Apps Tab
    // =========================================================================
    private void RefreshExcludedAppsTab()
    {
        PopulateRunningAppsCombo(forceRefresh: false);
        ExcludedAppsListPanel.Children.Clear();

        var excluded = _app.State.Settings.ExcludedAppIdentifiers;
        if (excluded.Count == 0)
        {
            ExcludedAppsListPanel.Children.Add(new TextBlock
            {
                Text = "No excluded apps yet.",
                Opacity = 0.72,
                Margin = new Thickness(4, 12, 0, 0),
            });
            return;
        }

        foreach (var appId in excluded)
        {
            var captured = appId;
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var removeBtn = new Button { Content = "Remove", Padding = new Thickness(10, 3, 10, 3) };
            AutomationProperties.SetName(removeBtn, $"Remove {appId} from excluded apps");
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

    private void PopulateRunningAppsCombo(bool forceRefresh)
    {
        if (forceRefresh || _cachedRunningApps.Count == 0)
        {
            _cachedRunningApps = _app.GetRunningExternalApps();
        }
        var excludedSet = new HashSet<string>(_app.State.Settings.ExcludedAppIdentifiers, StringComparer.OrdinalIgnoreCase);
        RunningAppsCombo.Items.Clear();
        foreach (var app in _cachedRunningApps)
        {
            if (excludedSet.Contains(app.AppId)) continue;
            RunningAppsCombo.Items.Add(new RunningAppDropdownItem($"{app.DisplayName} ({app.AppId})", app.AppId));
        }
        if (RunningAppsCombo.Items.Count > 0) RunningAppsCombo.SelectedIndex = 0;
    }

    private void OnRefreshRunningAppsClick(object sender, RoutedEventArgs e) => PopulateRunningAppsCombo(forceRefresh: true);

    private void OnManualAppKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OnAddManualAppClick(sender, e);
            e.Handled = true;
        }
    }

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

    private void OnInstallUpdateClick(object sender, RoutedEventArgs e)
    {
        _ = _app.InstallAvailableUpdateAsync(showErrorDialog: true);
    }

    private void UpdateStatusLabels(UpdateCheckState state)
    {
        var text = state switch
        {
            UpdateCheckState.Idle => "",
            UpdateCheckState.Checking => "Checking GitHub Releases…",
            UpdateCheckState.UpToDate up => $"Up to date (v{up.CurrentVersion})",
            UpdateCheckState.Available av => $"Update available: {av.TagName}",
            UpdateCheckState.Downloading dl => UpdateReleaseEvaluator.FormatDownloadProgress(
                dl.TagName,
                dl.Progress,
                dl.DownloadedBytes,
                dl.TotalBytes),
            UpdateCheckState.Installing inst => UpdateReleaseEvaluator.FormatInstallingMessage(inst.TagName),
            UpdateCheckState.Relaunching => UpdateReleaseEvaluator.FormatRelaunchingMessage(),
            UpdateCheckState.Failed f => f.Message,
            _ => "",
        };
        GeneralUpdateStatusText.Text = text;
        AboutUpdateStatusText.Text = text;

        var busy = _app.UpdateChecker.IsBusy;
        GeneralCheckUpdatesBtn.IsEnabled = !busy;
        AboutCheckUpdatesBtn.IsEnabled = !busy;

        var canInstall = state is UpdateCheckState.Available avail &&
                         avail.CanInstallDirectly &&
                         UpdateChecker.CanInstallInPlace;
        var installVis = canInstall ? Visibility.Visible : Visibility.Collapsed;
        GeneralInstallUpdateBtn.Visibility = installVis;
        AboutInstallUpdateBtn.Visibility = installVis;
    }

    private void OnOpenWebsiteClick(object sender, RoutedEventArgs e) => AppController.OpenUrl("https://tessergrid.app");
    private void OnOpenGitHubClick(object sender, RoutedEventArgs e) => AppController.OpenUrl("https://github.com/TesserGrid/tessergrid-windows");
    private void OnOpenReleasesClick(object sender, RoutedEventArgs e) => AppController.OpenUrl("https://github.com/TesserGrid/tessergrid-windows/releases");
    private void OnOpenIssuesClick(object sender, RoutedEventArgs e) => AppController.OpenUrl("https://github.com/TesserGrid/tessergrid-windows/issues");
}
