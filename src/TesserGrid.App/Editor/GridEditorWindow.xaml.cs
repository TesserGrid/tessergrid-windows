using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using TesserGrid.App.Native;
using TesserGrid.App.State;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.Editor;

public partial class GridEditorWindow : Window
{
    private sealed record PresetDropdownItem(string Label, string? LayoutId, bool IsHeader)
    {
        public override string ToString() => Label;
    }

    private sealed record DisplayDropdownItem(string Label, DisplayInfo Display)
    {
        public override string ToString() => Label;
    }

    private readonly AppController _app;
    private readonly GridEditorSession _session;
    private string? _targetSpaceId;
    private bool _suppressUiEvents;
    private bool _forceClosing;

    // Active pointer drag tracking
    private EditorDividerRef? _draggingDivider;
    private ResolvedMosaicDivider? _draggingMosaicInfo;
    private Point _lastDragCanvasPos;

    internal GridEditorWindow(
        AppController app,
        IReadOnlyList<DisplayInfo> displays,
        DisplayInfo targetDisplay,
        string? spaceId,
        string? workspaceLabel)
    {
        InitializeComponent();
        _app = app;
        _targetSpaceId = spaceId;

        var initialLayout = app.State.ResolveLayoutForWorkspace(targetDisplay.Id, spaceId);
        _session = new GridEditorSession(
            displays,
            targetDisplay,
            workspaceLabel,
            app.State.Layouts,
            initialLayout,
            new GridEditorSessionCallbacks
            {
                OnSelectDisplay = SwitchDisplayInternal,
                OnSaveAndApply = (saved, disp) =>
                {
                    _app.Core.SaveLayout(saved, disp.Id, _targetSpaceId);
                    ForceCloseWithoutPrompt();
                },
                OnSaveLayoutOnly = (saved, disp) =>
                {
                    _app.Core.SaveLayoutOnly(saved, disp.Id, _targetSpaceId);
                },
                OnCreateLayout = (created, disp) =>
                {
                    _app.Core.SaveLayout(created, disp.Id, _targetSpaceId);
                    RefreshAllUi();
                },
                OnDeleteLayout = id => _app.Core.RemoveLayout(id),
                OnResetAllLayouts = () => _app.Core.ResetAllLayoutsToDefaults(),
                OnCancel = ForceCloseWithoutPrompt,
            });

        SourceInitialized += (_, _) => PositionOnTargetDisplay();
        Loaded += (_, _) => RefreshAllUi();
        Closing += (_, e) =>
        {
            if (!_forceClosing && _session.HasUnsavedChanges)
            {
                e.Cancel = true;
                _session.RequestCancel();
                RefreshUnsavedModal();
            }
        };
    }

    public bool HasUnsavedChanges => _session.HasUnsavedChanges;
    public string DraftLayoutName => _session.DraftLayout.Name;
    public string TargetDisplayId => _session.TargetDisplay.Id;

    public void RequestClose()
    {
        _session.RequestCancel();
        RefreshUnsavedModal();
    }

    public void SaveDraftInPlace()
    {
        _session.SaveCurrentDraftInPlace();
        RefreshAllUi();
    }

    public void ForceCloseWithoutPrompt()
    {
        _forceClosing = true;
        Close();
    }

    internal void SwitchToDisplay(DisplayInfo display, string? spaceId, string? workspaceLabel)
    {
        _targetSpaceId = spaceId;
        if (string.Equals(display.Id, _session.TargetDisplay.Id, StringComparison.Ordinal))
        {
            RefreshAllUi();
            return;
        }
        _session.RequestSelectDisplay(display);
        RefreshUnsavedModal();
    }

    internal void SyncExternalSelection(GridLayout layout, IReadOnlyList<GridLayout> allLayouts)
    {
        _session.SyncExternalSelection(layout, allLayouts);
        RefreshAllUi();
    }

    private void SwitchDisplayInternal(DisplayInfo display)
    {
        var ws = _app.GetActiveWorkspace(display.Id);
        _targetSpaceId = ws?.Id;
        var layout = _app.State.ResolveLayoutForWorkspace(display.Id, _targetSpaceId);
        _session.LoadDisplay(display, layout, ws is not null ? _app.Core.DisplayNameForWorkspace(ws) : null);
        PositionOnTargetDisplay();
        RefreshAllUi();
    }

    private void PositionOnTargetDisplay()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var wa = _session.TargetDisplay.WorkArea;
        Win32Interop.SetWindowPos(
            hwnd,
            Win32Interop.HWND_TOPMOST,
            (int)Math.Round(wa.X),
            (int)Math.Round(wa.Y),
            Math.Max(1, (int)Math.Round(wa.Width)),
            Math.Max(1, (int)Math.Round(wa.Height)),
            Win32Interop.SWP_SHOWWINDOW);
    }

    private void RefreshAllUi()
    {
        _suppressUiEvents = true;
        try
        {
            var layout = _session.DraftLayout;

            // Preset dropdown (grouped Default / Custom)
            PresetCombo.Items.Clear();
            var defaults = _session.DefaultLayouts;
            var customs = _session.CustomLayouts;
            PresetDropdownItem? selectedPresetItem = null;

            if (defaults.Count > 0)
            {
                PresetCombo.Items.Add(new ComboBoxItem { Content = "── Default ──", IsEnabled = false, FontWeight = FontWeights.SemiBold });
                foreach (var l in defaults)
                {
                    var item = new PresetDropdownItem(l.Name, l.Id, false);
                    var cbi = new ComboBoxItem { Content = item.Label, Tag = item };
                    PresetCombo.Items.Add(cbi);
                    if (string.Equals(l.Id, layout.Id, StringComparison.Ordinal)) selectedPresetItem = item;
                }
            }
            if (customs.Count > 0)
            {
                PresetCombo.Items.Add(new ComboBoxItem { Content = "── Custom ──", IsEnabled = false, FontWeight = FontWeights.SemiBold });
                foreach (var l in customs)
                {
                    var item = new PresetDropdownItem(l.Name, l.Id, false);
                    var cbi = new ComboBoxItem { Content = item.Label, Tag = item };
                    PresetCombo.Items.Add(cbi);
                    if (string.Equals(l.Id, layout.Id, StringComparison.Ordinal)) selectedPresetItem = item;
                }
            }
            if (selectedPresetItem is not null)
            {
                foreach (var obj in PresetCombo.Items)
                {
                    if (obj is ComboBoxItem cbi && cbi.Tag is PresetDropdownItem p && p.LayoutId == selectedPresetItem.LayoutId)
                    {
                        PresetCombo.SelectedItem = cbi;
                        break;
                    }
                }
            }

            if (LayoutNameBox.Text != layout.Name)
            {
                LayoutNameBox.Text = layout.Name;
            }

            // Monitor switcher
            if (_session.Displays.Count > 1)
            {
                MonitorCombo.Visibility = Visibility.Visible;
                MonitorCombo.Items.Clear();
                foreach (var d in _session.Displays)
                {
                    var label = DisplayHelpers.DisambiguatedDisplayName(d, _session.Displays);
                    var item = new DisplayDropdownItem(label, d);
                    MonitorCombo.Items.Add(item);
                    if (string.Equals(d.Id, _session.TargetDisplay.Id, StringComparison.Ordinal))
                    {
                        MonitorCombo.SelectedItem = item;
                    }
                }
            }
            else
            {
                MonitorCombo.Visibility = Visibility.Collapsed;
            }

            // Workspace badge
            if (!string.IsNullOrWhiteSpace(_session.WorkspaceLabel))
            {
                WorkspaceBadge.Visibility = Visibility.Visible;
                WorkspaceBadgeText.Text = _session.WorkspaceLabel;
            }
            else
            {
                WorkspaceBadge.Visibility = Visibility.Collapsed;
            }

            // HUD top/bottom toggle
            HudContainer.VerticalAlignment = _session.HudAtTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            FlipHudButton.Content = _session.HudAtTop ? "↓ Bottom" : "↑ Top";

            // Regular vs Mosaic controls
            RegularControlsPanel.Visibility = layout.IsMosaic ? Visibility.Collapsed : Visibility.Visible;
            MosaicControlsPanel.Visibility = layout.IsMosaic ? Visibility.Visible : Visibility.Collapsed;
            ColCountText.Text = layout.ColumnCount.ToString();
            RowCountText.Text = layout.RowCount.ToString();
            MosaicTileCountText.Text = $"Dynamic Mosaic • {layout.TileCount} tiles";
            EqualizeButton.Content = layout.IsMosaic ? "Equalize Splits" : "Equalize";

            // Spacing sliders
            GapSlider.Value = Math.Clamp(Math.Round(layout.CellGap), 0, 48);
            GapValueText.Text = $"{(int)Math.Round(layout.CellGap)} px";
            MarginSlider.Value = Math.Clamp(Math.Round(layout.OuterMargin), 0, 48);
            MarginValueText.Text = $"{(int)Math.Round(layout.OuterMargin)} px";

            // Undo/Redo & Delete & Save states
            UndoButton.IsEnabled = _session.CanUndo;
            RedoButton.IsEnabled = _session.CanRedo;
            DeleteButton.IsEnabled = _session.CanDeleteCurrentLayout;
            SaveButton.Content = _session.WillForkDefaultOnSave ? "Save as Custom" : "Save & Apply";
            SaveButton.ToolTip = _session.WillForkDefaultOnSave
                ? "Default presets are read-only — saving will create a new Custom grid and preserve the Default."
                : "Save changes and apply this grid to the current workspace.";
        }
        finally
        {
            _suppressUiEvents = false;
        }

        RefreshUnsavedModal();
        RenderCanvas();
    }

    private void RefreshUnsavedModal()
    {
        var pending = _session.PendingAction;
        if (pending is null)
        {
            UnsavedModalBackdrop.Visibility = Visibility.Collapsed;
            return;
        }
        var summary = _session.GetPendingActionSummary(pending);
        UnsavedModalTitle.Text = summary.Title;
        UnsavedModalMessage.Text = summary.Message;
        UnsavedSaveBtn.Content = summary.SaveButtonTitle;
        UnsavedDiscardBtn.Content = summary.DiscardButtonTitle;
        UnsavedModalBackdrop.Visibility = Visibility.Visible;
    }

    private double GetCanvasScale()
    {
        var wa = _session.TargetDisplay.WorkArea;
        if (EditorCanvas.ActualWidth > 10 && wa.Width > 10)
        {
            return EditorCanvas.ActualWidth / wa.Width;
        }
        var dpi = _session.TargetDisplay.DpiScale > 0.25 ? _session.TargetDisplay.DpiScale : 1.0;
        return 1.0 / dpi;
    }

    private void RenderCanvas()
    {
        EditorCanvas.Children.Clear();

        var layout = _session.DraftLayout;
        var wa = _session.TargetDisplay.WorkArea;
        var scale = GetCanvasScale();
        var accent = SystemThemeObserver.GetAccentColor();

        // 1. Optional 5% Shift-snap ruler lines while dragging
        if (_session.IsShiftSnapActive && _session.ActiveDivider is not null)
        {
            RenderSnapGuides(wa, scale, layout, accent);
        }

        // 2. Render Tiles
        var tiles = FrameCalculator.ResolveTiles(layout, wa);
        var usable = FrameCalculator.UsableBounds(layout, wa);

        foreach (var tile in tiles)
        {
            var isAdjacent = tile.Target switch
            {
                SnapTarget.Regular reg => _session.IsCellAdjacentToActiveDivider(reg.Span.RowStart, reg.Span.ColStart),
                SnapTarget.Mosaic mos => _session.IsMosaicTileAdjacentToActiveDivider(mos.LeafIds.FirstOrDefault() ?? ""),
                _ => false,
            };

            var left = (tile.Rect.X - wa.X) * scale;
            var top = (tile.Rect.Y - wa.Y) * scale;
            var w = Math.Max(8, tile.Rect.Width * scale);
            var h = Math.Max(8, tile.Rect.Height * scale);

            var pctW = usable.Width > 0 ? Math.Round(tile.Rect.Width / usable.Width * 100) : 100;
            var pctH = usable.Height > 0 ? Math.Round(tile.Rect.Height / usable.Height * 100) : 100;

            var tileBorder = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(isAdjacent
                    ? Color.FromArgb(85, accent.R, accent.G, accent.B)
                    : Color.FromArgb(62, 28, 33, 46)),
                BorderBrush = new SolidColorBrush(isAdjacent
                    ? Color.FromArgb(245, accent.R, accent.G, accent.B)
                    : Color.FromArgb(145, 255, 255, 255)),
                BorderThickness = new Thickness(isAdjacent ? 2.2 : 1.25),
            };

            var contentStack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            contentStack.Children.Add(new TextBlock
            {
                Text = tile.Label,
                Foreground = Brushes.White,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            contentStack.Children.Add(new TextBlock
            {
                Text = $"{pctW}% × {pctH}%   •   {(int)Math.Round(tile.Rect.Width)} × {(int)Math.Round(tile.Rect.Height)} px",
                Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xD2, 0xE6)),
                FontSize = 11.5,
                Margin = new Thickness(0, 3, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
            });

            // Inline Mosaic tile controls (Split |, Split —, Merge ×)
            if (tile.LeafId is { } leafId && w >= 120 && h >= 80)
            {
                var btnRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 10, 0, 0),
                };

                btnRow.Children.Add(MakeTileActionButton("Split |", () =>
                {
                    if (_session.SplitMosaicTile(leafId, TrackAxis.Column)) RefreshAllUi();
                }));
                btnRow.Children.Add(MakeTileActionButton("Split —", () =>
                {
                    if (_session.SplitMosaicTile(leafId, TrackAxis.Row)) RefreshAllUi();
                }));

                if (layout.TileCount > 1)
                {
                    btnRow.Children.Add(MakeTileActionButton("Merge ×", () =>
                    {
                        if (_session.RemoveMosaicTile(leafId)) RefreshAllUi();
                    }, isDanger: true));
                }

                contentStack.Children.Add(btnRow);
            }

            tileBorder.Child = contentStack;
            Canvas.SetLeft(tileBorder, left);
            Canvas.SetTop(tileBorder, top);
            EditorCanvas.Children.Add(tileBorder);
        }

        // 3. Render Draggable Dividers
        if (layout.IsMosaic)
        {
            var (_, mosaicDividers) = FrameCalculator.MosaicGeometry(layout, wa);
            foreach (var div in mosaicDividers)
            {
                RenderMosaicDividerHandle(div, wa, scale, accent);
            }
        }
        else
        {
            var colPositions = FrameCalculator.DividerPositions(TrackAxis.Column, layout, wa);
            for (var i = 0; i < colPositions.Length; i++)
            {
                RenderRegularDividerHandle(TrackAxis.Column, i, colPositions[i], usable, wa, scale, accent);
            }

            var rowPositions = FrameCalculator.DividerPositions(TrackAxis.Row, layout, wa);
            for (var i = 0; i < rowPositions.Length; i++)
            {
                RenderRegularDividerHandle(TrackAxis.Row, i, rowPositions[i], usable, wa, scale, accent);
            }
        }

        // 4. Live drag readout pill
        if (_draggingDivider is not null)
        {
            RenderLiveDragBadge(layout, accent);
        }
    }

    private void RenderSnapGuides(GridRect wa, double scale, GridLayout layout, Color accent)
    {
        var usable = FrameCalculator.UsableBounds(layout, wa);
        var brush = new SolidColorBrush(Color.FromArgb(95, accent.R, accent.G, accent.B));
        var dash = new DoubleCollection { 4, 4 };

        var isCol = _session.ActiveDivider is EditorDividerRef.Regular { Axis: TrackAxis.Column } ||
                    (_draggingMosaicInfo?.Axis == TrackAxis.Column);

        for (var pct = 5; pct <= 95; pct += 5)
        {
            var frac = pct / 100.0;
            if (isCol)
            {
                var x = (usable.X + usable.Width * frac - wa.X) * scale;
                EditorCanvas.Children.Add(new Line
                {
                    X1 = x,
                    X2 = x,
                    Y1 = (usable.Y - wa.Y) * scale,
                    Y2 = (usable.MaxY - wa.Y) * scale,
                    Stroke = brush,
                    StrokeThickness = pct % 25 == 0 ? 1.5 : 0.8,
                    StrokeDashArray = dash,
                    IsHitTestVisible = false,
                });
            }
            else
            {
                var y = (usable.Y + usable.Height * frac - wa.Y) * scale;
                EditorCanvas.Children.Add(new Line
                {
                    X1 = (usable.X - wa.X) * scale,
                    X2 = (usable.MaxX - wa.X) * scale,
                    Y1 = y,
                    Y2 = y,
                    Stroke = brush,
                    StrokeThickness = pct % 25 == 0 ? 1.5 : 0.8,
                    StrokeDashArray = dash,
                    IsHitTestVisible = false,
                });
            }
        }
    }

    private void RenderRegularDividerHandle(
        TrackAxis axis,
        int index,
        double physPos,
        GridRect usable,
        GridRect wa,
        double scale,
        Color accent)
    {
        var divRef = new EditorDividerRef.Regular(axis, index);
        var isActive = Equals(_session.ActiveDivider, divRef);
        var isFocused = Equals(_session.FocusedDivider, divRef);

        const double hitSize = 18;
        var handle = new Border
        {
            Background = Brushes.Transparent,
            Cursor = axis == TrackAxis.Column ? Cursors.SizeWE : Cursors.SizeNS,
            Tag = divRef,
        };

        var pill = new Border
        {
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(isActive || isFocused
                ? accent
                : Color.FromArgb(215, 226, 232, 240)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Width = axis == TrackAxis.Column ? (isActive || isFocused ? 6 : 4) : 44,
            Height = axis == TrackAxis.Column ? 44 : (isActive || isFocused ? 6 : 4),
        };
        handle.Child = pill;

        if (axis == TrackAxis.Column)
        {
            handle.Width = hitSize;
            handle.Height = Math.Max(20, usable.Height * scale);
            Canvas.SetLeft(handle, (physPos - wa.X) * scale - hitSize / 2.0);
            Canvas.SetTop(handle, (usable.Y - wa.Y) * scale);
        }
        else
        {
            handle.Width = Math.Max(20, usable.Width * scale);
            handle.Height = hitSize;
            Canvas.SetLeft(handle, (usable.X - wa.X) * scale);
            Canvas.SetTop(handle, (physPos - wa.Y) * scale - hitSize / 2.0);
        }

        // Context menu on right-click
        var ctx = new ContextMenu();
        var removeItem = new MenuItem { Header = "Remove Divider" };
        removeItem.Click += (_, _) =>
        {
            if (_session.RemoveDivider(axis, index)) RefreshAllUi();
        };
        var eqAxis = new MenuItem { Header = axis == TrackAxis.Column ? "Equalize Columns" : "Equalize Rows" };
        eqAxis.Click += (_, _) =>
        {
            if (_session.Equalize(axis)) RefreshAllUi();
        };
        var eqAll = new MenuItem { Header = "Equalize All Tracks" };
        eqAll.Click += (_, _) =>
        {
            if (_session.Equalize()) RefreshAllUi();
        };
        ctx.Items.Add(removeItem);
        ctx.Items.Add(new Separator());
        ctx.Items.Add(eqAxis);
        ctx.Items.Add(eqAll);
        handle.ContextMenu = ctx;

        handle.MouseLeftButtonDown += (_, e) =>
        {
            _draggingDivider = divRef;
            _draggingMosaicInfo = null;
            _session.FocusedDivider = divRef;
            _session.ActiveDivider = divRef;
            _lastDragCanvasPos = e.GetPosition(EditorCanvas);
            EditorCanvas.CaptureMouse();
            e.Handled = true;
            RenderCanvas();
        };

        EditorCanvas.Children.Add(handle);
    }

    private void RenderMosaicDividerHandle(
        ResolvedMosaicDivider div,
        GridRect wa,
        double scale,
        Color accent)
    {
        var divRef = new EditorDividerRef.Mosaic(div.Id);
        var isActive = Equals(_session.ActiveDivider, divRef);
        var isFocused = Equals(_session.FocusedDivider, divRef);

        const double hitSize = 18;
        var handle = new Border
        {
            Background = Brushes.Transparent,
            Cursor = div.Axis == TrackAxis.Column ? Cursors.SizeWE : Cursors.SizeNS,
            Tag = divRef,
        };

        var pill = new Border
        {
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(isActive || isFocused
                ? accent
                : Color.FromArgb(215, 226, 232, 240)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Width = div.Axis == TrackAxis.Column ? (isActive || isFocused ? 6 : 4) : 44,
            Height = div.Axis == TrackAxis.Column ? 44 : (isActive || isFocused ? 6 : 4),
        };
        handle.Child = pill;

        if (div.Axis == TrackAxis.Column)
        {
            handle.Width = hitSize;
            handle.Height = Math.Max(20, div.Bounds.Height * scale);
            Canvas.SetLeft(handle, (div.Position - wa.X) * scale - hitSize / 2.0);
            Canvas.SetTop(handle, (div.Bounds.Y - wa.Y) * scale);
        }
        else
        {
            handle.Width = Math.Max(20, div.Bounds.Width * scale);
            handle.Height = hitSize;
            Canvas.SetLeft(handle, (div.Bounds.X - wa.X) * scale);
            Canvas.SetTop(handle, (div.Position - wa.Y) * scale - hitSize / 2.0);
        }

        var ctx = new ContextMenu();
        var eqSplits = new MenuItem { Header = "Equalize All Splits" };
        eqSplits.Click += (_, _) =>
        {
            if (_session.Equalize()) RefreshAllUi();
        };
        ctx.Items.Add(eqSplits);
        handle.ContextMenu = ctx;

        handle.MouseLeftButtonDown += (_, e) =>
        {
            _draggingDivider = divRef;
            _draggingMosaicInfo = div;
            _session.FocusedDivider = divRef;
            _session.ActiveDivider = divRef;
            _lastDragCanvasPos = e.GetPosition(EditorCanvas);
            EditorCanvas.CaptureMouse();
            e.Handled = true;
            RenderCanvas();
        };

        EditorCanvas.Children.Add(handle);
    }

    private void RenderLiveDragBadge(GridLayout layout, Color accent)
    {
        string text;
        if (_draggingDivider is EditorDividerRef.Regular reg)
        {
            var sizes = reg.Axis == TrackAxis.Column ? layout.ColumnFractions : layout.RowFractions;
            if (reg.Index < 0 || reg.Index + 1 >= sizes.Length) return;
            var leftPct = (int)Math.Round(sizes[reg.Index] * 100);
            var rightPct = (int)Math.Round(sizes[reg.Index + 1] * 100);
            text = reg.Axis == TrackAxis.Column ? $"{leftPct}%  |  {rightPct}%" : $"{leftPct}%  —  {rightPct}%";
        }
        else if (_draggingDivider is EditorDividerRef.Mosaic mos && layout.MosaicRoot is not null)
        {
            var info = layout.MosaicRoot.FindSplitInfo(mos.SplitId);
            if (!info.HasValue) return;
            var p1 = (int)Math.Round(info.Value.Ratio * 100);
            var p2 = 100 - p1;
            text = info.Value.Axis == TrackAxis.Column ? $"{p1}%  |  {p2}%" : $"{p1}%  —  {p2}%";
        }
        else
        {
            return;
        }

        if (_session.IsShiftSnapActive)
        {
            text += "   5% SNAP";
        }

        var badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 18, 22, 32)),
            BorderBrush = new SolidColorBrush(accent),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = text,
                Foreground = Brushes.White,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
            },
        };

        var x = Math.Clamp(_lastDragCanvasPos.X + 16, 16, Math.Max(16, EditorCanvas.ActualWidth - 180));
        var y = Math.Clamp(_lastDragCanvasPos.Y - 36, 16, Math.Max(16, EditorCanvas.ActualHeight - 60));
        Canvas.SetLeft(badge, x);
        Canvas.SetTop(badge, y);
        EditorCanvas.Children.Add(badge);
    }

    private Button MakeTileActionButton(string label, Action onClick, bool isDanger = false)
    {
        var btn = new Button
        {
            Content = label,
            Margin = new Thickness(3, 0, 3, 0),
            Padding = new Thickness(8, 3, 8, 3),
            FontSize = 11.5,
            Background = new SolidColorBrush(isDanger ? Color.FromRgb(0x45, 0x1E, 0x24) : Color.FromRgb(0x27, 0x2C, 0x3C)),
            Foreground = new SolidColorBrush(isDanger ? Color.FromRgb(0xFC, 0xA5, 0xA5) : Colors.White),
            BorderBrush = new SolidColorBrush(isDanger ? Color.FromArgb(110, 239, 68, 68) : Color.FromArgb(80, 255, 255, 255)),
            Style = (Style)FindResource("ModernButtonStyle"),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    // Pointer events for divider dragging
    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingDivider is null) return;
        var pos = e.GetPosition(EditorCanvas);
        _lastDragCanvasPos = pos;

        var wa = _session.TargetDisplay.WorkArea;
        var scale = GetCanvasScale();
        var physX = wa.X + pos.X / scale;
        var physY = wa.Y + pos.Y / scale;
        double? snapStep = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.05 : null;

        if (_draggingDivider is EditorDividerRef.Regular reg)
        {
            var coord = reg.Axis == TrackAxis.Column ? physX : physY;
            _session.DragDivider(reg.Axis, reg.Index, coord, wa, snapStep);
            RenderCanvas();
            UpdateUndoRedoAndSaveButtons();
        }
        else if (_draggingDivider is EditorDividerRef.Mosaic && _draggingMosaicInfo is not null)
        {
            var coord = _draggingMosaicInfo.Axis == TrackAxis.Column ? physX : physY;
            _session.DragMosaicDivider(_draggingMosaicInfo, coord, snapStep);
            RenderCanvas();
            UpdateUndoRedoAndSaveButtons();
        }
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingDivider is null) return;
        _draggingDivider = null;
        _draggingMosaicInfo = null;
        EditorCanvas.ReleaseMouseCapture();
        _session.EndDividerDrag();
        RefreshAllUi();
    }

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsLoaded) RenderCanvas();
    }

    private void UpdateUndoRedoAndSaveButtons()
    {
        UndoButton.IsEnabled = _session.CanUndo;
        RedoButton.IsEnabled = _session.CanRedo;
        SaveButton.Content = _session.WillForkDefaultOnSave ? "Save as Custom" : "Save & Apply";
    }

    // Keyboard shortcuts inside Grid Editor
    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

        // If unsaved modal is visible, Escape dismisses it
        if (_session.PendingAction is not null)
        {
            if (e.Key == Key.Escape)
            {
                _session.CancelPendingAction();
                RefreshUnsavedModal();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.Escape)
        {
            _session.RequestCancel();
            RefreshUnsavedModal();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.Return)
        {
            _session.SaveAndClose();
            e.Handled = true;
            return;
        }

        // Let TextBox handle normal typing
        if (LayoutNameBox.IsKeyboardFocusWithin)
        {
            return;
        }

        if (ctrl && e.Key == Key.Z)
        {
            if (shift ? _session.Redo() : _session.Undo()) RefreshAllUi();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.Y)
        {
            if (_session.Redo()) RefreshAllUi();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Tab)
        {
            _session.CycleFocusedDivider(shift ? -1 : 1);
            RenderCanvas();
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            if (_session.FocusedDivider is null)
            {
                _session.CycleFocusedDivider(1);
            }
            var dir = e.Key switch
            {
                Key.Left => GridDirection.Left,
                Key.Right => GridDirection.Right,
                Key.Up => GridDirection.Up,
                _ => GridDirection.Down,
            };
            if (_session.NudgeFocusedDivider(dir, finePrecision: alt))
            {
                RefreshAllUi();
            }
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Delete or Key.Back)
        {
            if (_session.RemoveFocusedDivider())
            {
                RefreshAllUi();
                e.Handled = true;
            }
        }
    }

    // HUD toolbar handlers
    private void OnPresetComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (PresetCombo.SelectedItem is ComboBoxItem cbi &&
            cbi.Tag is PresetDropdownItem item &&
            !string.IsNullOrWhiteSpace(item.LayoutId))
        {
            _session.RequestSelectPreset(item.LayoutId);
            RefreshAllUi();
        }
    }

    private void OnMonitorComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (MonitorCombo.SelectedItem is DisplayDropdownItem item)
        {
            _session.RequestSelectDisplay(item.Display);
            RefreshAllUi();
        }
    }

    private void OnLayoutNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _session.SetName(LayoutNameBox.Text, continuous: true);
        UpdateUndoRedoAndSaveButtons();
    }

    private void OnLayoutNameLostFocus(object sender, RoutedEventArgs e)
    {
        _session.EndContinuousEdit();
        UpdateUndoRedoAndSaveButtons();
    }

    private void OnNewPresetClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        foreach (var tmpl in NewLayoutTemplateExtensions.All)
        {
            var t = tmpl;
            var mi = new MenuItem { Header = t.DisplayName() };
            mi.Click += (_, _) =>
            {
                _session.RequestCreateNewPreset(t);
                RefreshAllUi();
            };
            menu.Items.Add(mi);
        }
        menu.PlacementTarget = NewPresetButton;
        menu.IsOpen = true;
    }

    private void OnDuplicateClick(object sender, RoutedEventArgs e)
    {
        _session.DuplicateCurrentPreset();
        RefreshAllUi();
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (!_session.CanDeleteCurrentLayout) return;
        var res = MessageBox.Show(
            this,
            $"Delete “{_session.DraftLayout.Name}”? Displays using it will fall back to another preset.",
            "Delete Grid Layout",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (res == MessageBoxResult.Yes && _session.DeleteCurrentPreset())
        {
            RefreshAllUi();
        }
    }

    private void OnResetAllClick(object sender, RoutedEventArgs e)
    {
        var res = MessageBox.Show(
            this,
            "Reset all grids to factory defaults? All custom grid presets and per-monitor/desktop layout assignments will be cleared. Your General settings and Shortcuts will be kept.",
            "Reset All Grids",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (res == MessageBoxResult.Yes)
        {
            _session.ResetAllLayouts();
            RefreshAllUi();
        }
    }

    private void OnUndoClick(object sender, RoutedEventArgs e)
    {
        if (_session.Undo()) RefreshAllUi();
    }

    private void OnRedoClick(object sender, RoutedEventArgs e)
    {
        if (_session.Redo()) RefreshAllUi();
    }

    private void OnFlipHudClick(object sender, RoutedEventArgs e)
    {
        _session.ToggleHudPosition();
        RefreshAllUi();
    }

    private void OnAddColClick(object sender, RoutedEventArgs e)
    {
        if (_session.AddTrack(TrackAxis.Column)) RefreshAllUi();
    }

    private void OnRemoveColClick(object sender, RoutedEventArgs e)
    {
        if (_session.RemoveTrack(TrackAxis.Column)) RefreshAllUi();
    }

    private void OnAddRowClick(object sender, RoutedEventArgs e)
    {
        if (_session.AddTrack(TrackAxis.Row)) RefreshAllUi();
    }

    private void OnRemoveRowClick(object sender, RoutedEventArgs e)
    {
        if (_session.RemoveTrack(TrackAxis.Row)) RefreshAllUi();
    }

    private void OnConvertMosaicClick(object sender, RoutedEventArgs e)
    {
        if (_session.ConvertToDynamicMosaic()) RefreshAllUi();
    }

    private void OnEqualizeClick(object sender, RoutedEventArgs e)
    {
        if (_session.Equalize()) RefreshAllUi();
    }

    private void OnSliderDragStarted(object sender, MouseButtonEventArgs e)
    {
        _session.BeginContinuousEdit();
    }

    private void OnSliderDragCompleted(object sender, MouseButtonEventArgs e)
    {
        _session.EndContinuousEdit();
        UpdateUndoRedoAndSaveButtons();
    }

    private void OnGapSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _session.SetWindowGap(Math.Round(e.NewValue), continuous: true);
        GapValueText.Text = $"{(int)Math.Round(e.NewValue)} px";
        RenderCanvas();
        UpdateUndoRedoAndSaveButtons();
    }

    private void OnMarginSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _session.SetOuterMargin(Math.Round(e.NewValue), continuous: true);
        MarginValueText.Text = $"{(int)Math.Round(e.NewValue)} px";
        RenderCanvas();
        UpdateUndoRedoAndSaveButtons();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        _session.RequestCancel();
        RefreshUnsavedModal();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        _session.SaveAndClose();
    }

    private void OnUnsavedSaveClick(object sender, RoutedEventArgs e)
    {
        _session.ConfirmPendingAction(saveFirst: true);
        RefreshAllUi();
    }

    private void OnUnsavedDiscardClick(object sender, RoutedEventArgs e)
    {
        _session.ConfirmPendingAction(saveFirst: false);
        RefreshAllUi();
    }

    private void OnUnsavedCancelClick(object sender, RoutedEventArgs e)
    {
        _session.CancelPendingAction();
        RefreshUnsavedModal();
    }
}
