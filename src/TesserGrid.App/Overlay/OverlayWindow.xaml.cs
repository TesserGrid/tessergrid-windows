using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TesserGrid.App.Native;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Localization;
using TesserGrid.Core.Models;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.Overlay;

public partial class OverlayWindow : Window
{
    private readonly DispatcherTimer _autoHideTimer;
    private bool _isShowing;
    private bool _isQuickSnapMode;
    private QuickSnapOverlayState? _quickSnapState;
    private SnapTarget? _quickSnapHighlight;
    private bool _quickSnapIsShiftSpanning;
    private Action<SnapTarget>? _quickSnapOnSelect;
    private Action? _quickSnapOnCancel;

    public OverlayWindow()
    {
        InitializeComponent();
        Focusable = true;
        SourceInitialized += OnSourceInitialized;
        PreviewKeyDown += OnQuickSnapPreviewKeyDown;
        Deactivated += OnWindowDeactivated;

        _autoHideTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _autoHideTimer.Tick += (_, _) => HideOverlay();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ApplyClickThroughStyle(clickThrough: !_isQuickSnapMode);
    }

    private void ApplyClickThroughStyle(bool clickThrough)
    {
        IsHitTestVisible = !clickThrough;
        OverlayCanvas.IsHitTestVisible = !clickThrough;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var exStyle = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE);
        exStyle |= Win32Interop.WS_EX_TOOLWINDOW;
        if (clickThrough)
        {
            exStyle |= Win32Interop.WS_EX_TRANSPARENT | Win32Interop.WS_EX_NOACTIVATE;
        }
        else
        {
            exStyle &= ~(Win32Interop.WS_EX_TRANSPARENT | Win32Interop.WS_EX_NOACTIVATE);
        }
        Win32Interop.SetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE, exStyle);
    }

    public void ShowDragOverlay(OverlayState state)
    {
        TeardownQuickSnap(invokeCancel: false);
        _autoHideTimer.Stop();
        Opacity = Math.Clamp(state.OverlayOpacity, 0.4, 1.0);
        ApplyClickThroughStyle(clickThrough: true);
        PositionOnDisplay(state.Display, activate: false);

        var palette = SystemThemeObserver.GetCurrentPalette();
        var accent = palette.Accent;
        var workArea = state.Display.WorkArea;
        var scale = GetDipScale(state.Display);

        OverlayCanvas.Children.Clear();

        var tiles = FrameCalculator.ResolveTiles(state.Layout, workArea);
        foreach (var tile in tiles)
        {
            DrawTileRect(
                tile.Rect,
                workArea,
                scale,
                fill: Color.FromArgb(46, 20, 24, 34),
                stroke: Color.FromArgb(130, 255, 255, 255),
                strokeThickness: 1.25,
                label: tile.Label,
                labelBrush: new SolidColorBrush(Color.FromArgb(190, 235, 240, 250)));
        }

        if (state.HighlightedTarget is not null)
        {
            var highlightRect = FrameCalculator.RectForTarget(state.HighlightedTarget, state.Layout, workArea);
            var dims = $"{(int)Math.Round(highlightRect.Width)} × {(int)Math.Round(highlightRect.Height)} px";
            DrawTileRect(
                highlightRect,
                workArea,
                scale,
                fill: Color.FromArgb(95, accent.R, accent.G, accent.B),
                stroke: Color.FromArgb(245, accent.R, accent.G, accent.B),
                strokeThickness: 2.5,
                label: state.IsSweepSpanning ? $"Span • {dims}" : dims,
                labelBrush: Brushes.White,
                badgeFill: Color.FromArgb(215, 18, 21, 30));
        }

        HudLockIcon.Visibility = state.IsGridLocked ? Visibility.Visible : Visibility.Collapsed;
        if (!string.IsNullOrWhiteSpace(state.WorkspaceName))
        {
            HudWorkspaceText.Text = state.WorkspaceName;
            HudWorkspaceBadge.Visibility = Visibility.Visible;
        }
        else
        {
            HudWorkspaceBadge.Visibility = Visibility.Collapsed;
        }

        HudTitleText.Text = $"{state.Layout.Name}  •  {state.Layout.SummaryLabel}";
        HudSubtitleText.Text = state.IsSweepSpanning
            ? "Sweeping multi-tile span — release to snap • Right-click or Esc to cancel"
            : $"Release to snap • Hold {state.SweepModifierLabel} to sweep across tiles • Right-click or Esc to cancel";
        HudSubtitleText.Visibility = Visibility.Visible;
        HudPill.Visibility = Visibility.Visible;
    }

    public void ShowQuickSnapOverlay(
        QuickSnapOverlayState state,
        Action<SnapTarget> onSelect,
        Action onCancel)
    {
        TeardownQuickSnap(invokeCancel: false);
        _autoHideTimer.Stop();

        _isQuickSnapMode = true;
        _quickSnapState = state;
        _quickSnapHighlight = state.HighlightedTarget;
        _quickSnapIsShiftSpanning = false;
        _quickSnapOnSelect = onSelect;
        _quickSnapOnCancel = onCancel;

        Opacity = Math.Clamp(state.OverlayOpacity, 0.4, 1.0);
        ApplyClickThroughStyle(clickThrough: false);
        PositionOnDisplay(state.Display, activate: true);
        RenderQuickSnapContents();

        Activate();
        Focus();
        Keyboard.Focus(this);
    }

    public void HideQuickSnapOverlay()
    {
        TeardownQuickSnap(invokeCancel: false);
        HideOverlay();
    }

    public void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target)
    {
        TeardownQuickSnap(invokeCancel: false);
        _autoHideTimer.Stop();
        Opacity = 1.0;
        ApplyClickThroughStyle(clickThrough: true);
        PositionOnDisplay(display, activate: false);

        var accent = SystemThemeObserver.GetAccentColor();
        var workArea = display.WorkArea;
        var scale = GetDipScale(display);

        OverlayCanvas.Children.Clear();
        HudPill.Visibility = Visibility.Collapsed;

        var tiles = FrameCalculator.ResolveTiles(layout, workArea);
        foreach (var tile in tiles)
        {
            DrawTileRect(
                tile.Rect,
                workArea,
                scale,
                fill: Color.FromArgb(14, 255, 255, 255),
                stroke: Color.FromArgb(75, 255, 255, 255),
                strokeThickness: 1.0,
                label: null,
                labelBrush: null);
        }

        var rect = FrameCalculator.RectForTarget(target, layout, workArea);
        DrawTileRect(
            rect,
            workArea,
            scale,
            fill: Color.FromArgb(72, accent.R, accent.G, accent.B),
            stroke: Color.FromArgb(235, accent.R, accent.G, accent.B),
            strokeThickness: 2.5,
            label: null,
            labelBrush: null);

        _autoHideTimer.Interval = TimeSpan.FromMilliseconds(420);
        _autoHideTimer.Start();
    }

    public void FlashToast(DisplayInfo display, string title, string subtitle)
    {
        TeardownQuickSnap(invokeCancel: false);
        _autoHideTimer.Stop();
        Opacity = 1.0;
        ApplyClickThroughStyle(clickThrough: true);
        PositionOnDisplay(display, activate: false);

        OverlayCanvas.Children.Clear();
        HudLockIcon.Visibility = Visibility.Collapsed;
        HudWorkspaceBadge.Visibility = Visibility.Collapsed;
        HudTitleText.Text = title;
        HudSubtitleText.Text = subtitle;
        HudSubtitleText.Visibility = string.IsNullOrWhiteSpace(subtitle) ? Visibility.Collapsed : Visibility.Visible;
        HudPill.Visibility = Visibility.Visible;

        _autoHideTimer.Interval = TimeSpan.FromMilliseconds(1200);
        _autoHideTimer.Start();
    }

    public void HideOverlay()
    {
        TeardownQuickSnap(invokeCancel: false);
        _autoHideTimer.Stop();
        if (!_isShowing) return;
        _isShowing = false;
        OverlayCanvas.Children.Clear();
        HudPill.Visibility = Visibility.Collapsed;
        ApplyClickThroughStyle(clickThrough: true);
        Hide();
    }

    private void RenderQuickSnapContents()
    {
        var state = _quickSnapState;
        if (state is null) return;

        var accent = SystemThemeObserver.GetAccentColor();
        var workArea = state.Display.WorkArea;
        var scale = GetDipScale(state.Display);

        OverlayCanvas.Children.Clear();

        var tiles = FrameCalculator.ResolveTiles(state.Layout, workArea);
        foreach (var tile in tiles)
        {
            var tileTarget = SnapTarget.FromTile(tile);
            var isHighlighted = _quickSnapHighlight is not null && _quickSnapHighlight.ContainsTile(tile);
            var keyLabel = FrameCalculator.QuickSnapKeyLabel(tile.DisplayIndex) ?? tile.DisplayIndex.ToString();

            var left = (tile.Rect.X - workArea.X) * scale;
            var top = (tile.Rect.Y - workArea.Y) * scale;
            var width = Math.Max(4, tile.Rect.Width * scale);
            var height = Math.Max(4, tile.Rect.Height * scale);

            var border = new Border
            {
                Width = width,
                Height = height,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(isHighlighted
                    ? Color.FromArgb(105, accent.R, accent.G, accent.B)
                    : Color.FromArgb(72, 20, 24, 34)),
                BorderBrush = new SolidColorBrush(isHighlighted
                    ? Color.FromArgb(245, accent.R, accent.G, accent.B)
                    : Color.FromArgb(145, 255, 255, 255)),
                BorderThickness = new Thickness(isHighlighted ? 2.5 : 1.25),
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = keyLabel,
                    Foreground = Brushes.White,
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };

            border.MouseEnter += (_, _) =>
            {
                if (!_isQuickSnapMode || _quickSnapIsShiftSpanning || (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                {
                    return;
                }
                _quickSnapHighlight = tileTarget;
                RenderQuickSnapContents();
            };

            border.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (!_isQuickSnapMode || _quickSnapState is null) return;
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _quickSnapHighlight is not null)
                {
                    _quickSnapIsShiftSpanning = true;
                    _quickSnapHighlight = FrameCalculator.UnionTarget(
                        _quickSnapHighlight,
                        tileTarget,
                        _quickSnapState.Layout,
                        _quickSnapState.Display.WorkArea);
                    RenderQuickSnapContents();
                }
                else
                {
                    CommitQuickSnap(tileTarget);
                }
            };

            border.MouseRightButtonDown += (_, e) =>
            {
                e.Handled = true;
                TeardownQuickSnap(invokeCancel: true);
                HideOverlay();
            };

            Canvas.SetLeft(border, left);
            Canvas.SetTop(border, top);
            OverlayCanvas.Children.Add(border);
        }

        HudLockIcon.Visibility = Visibility.Collapsed;
        if (!string.IsNullOrWhiteSpace(state.WorkspaceName))
        {
            HudWorkspaceText.Text = state.WorkspaceName;
            HudWorkspaceBadge.Visibility = Visibility.Visible;
        }
        else
        {
            HudWorkspaceBadge.Visibility = Visibility.Collapsed;
        }

        var prefix = !string.IsNullOrWhiteSpace(state.WindowAppName) ? $"{state.WindowAppName}  •  " : "";
        HudTitleText.Text = $"{prefix}{state.Layout.Name}  •  {state.Layout.SummaryLabel}";
        HudSubtitleText.Text = TesserGridStrings.T("Quick Snap — Press 1–9, 0, A–Z, Arrows (Shift to span), Enter, or Esc");
        HudSubtitleText.Visibility = Visibility.Visible;
        HudPill.Visibility = Visibility.Visible;
    }

    private void OnQuickSnapPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isQuickSnapMode || _quickSnapState is null) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var shiftHeld = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var otherMods = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0;
        var layout = _quickSnapState.Layout;
        var bounds = _quickSnapState.Display.WorkArea;

        if (key == Key.Escape)
        {
            TeardownQuickSnap(invokeCancel: true);
            HideOverlay();
            return;
        }

        if (key == Key.Return || (key == Key.Space && !shiftHeld && !otherMods))
        {
            var chosen = _quickSnapHighlight ?? FrameCalculator.TileTarget(1, layout, bounds);
            if (chosen is not null) CommitQuickSnap(chosen);
            else
            {
                TeardownQuickSnap(invokeCancel: true);
                HideOverlay();
            }
            return;
        }

        GridDirection? arrowDir = key switch
        {
            Key.Left => GridDirection.Left,
            Key.Right => GridDirection.Right,
            Key.Up => GridDirection.Up,
            Key.Down => GridDirection.Down,
            _ => null,
        };
        if (arrowDir.HasValue)
        {
            var current = _quickSnapHighlight ?? FrameCalculator.TileTarget(1, layout, bounds) ?? layout.FullGridTarget;
            if (shiftHeld)
            {
                _quickSnapIsShiftSpanning = true;
                _quickSnapHighlight = FrameCalculator.ExpandedTarget(current, arrowDir.Value, layout, bounds);
            }
            else
            {
                _quickSnapIsShiftSpanning = false;
                _quickSnapHighlight = FrameCalculator.MovedTarget(current, arrowDir.Value, layout, bounds);
            }
            RenderQuickSnapContents();
            return;
        }

        if (!otherMods)
        {
            var keyStr = ResolveQuickSnapKeyString(key);
            var tileIdx = FrameCalculator.OneBasedTileIndexForQuickSnapKey(keyStr);
            if (tileIdx.HasValue)
            {
                var target = FrameCalculator.TileTarget(tileIdx.Value, layout, bounds);
                if (target is not null)
                {
                    if (shiftHeld && _quickSnapHighlight is not null)
                    {
                        _quickSnapIsShiftSpanning = true;
                        _quickSnapHighlight = FrameCalculator.UnionTarget(_quickSnapHighlight, target, layout, bounds);
                        RenderQuickSnapContents();
                    }
                    else
                    {
                        CommitQuickSnap(target);
                    }
                }
            }
        }
    }

    private static string? ResolveQuickSnapKeyString(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
        >= Key.A and <= Key.Z => ((char)('A' + (key - Key.A))).ToString(),
        _ => null,
    };

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (!_isQuickSnapMode) return;
        TeardownQuickSnap(invokeCancel: true);
        HideOverlay();
    }

    private void CommitQuickSnap(SnapTarget target)
    {
        var handler = _quickSnapOnSelect;
        TeardownQuickSnap(invokeCancel: false);
        HideOverlay();
        handler?.Invoke(target);
    }

    private void TeardownQuickSnap(bool invokeCancel)
    {
        if (!_isQuickSnapMode) return;
        var cancelHandler = _quickSnapOnCancel;
        _isQuickSnapMode = false;
        _quickSnapState = null;
        _quickSnapHighlight = null;
        _quickSnapIsShiftSpanning = false;
        _quickSnapOnSelect = null;
        _quickSnapOnCancel = null;
        ApplyClickThroughStyle(clickThrough: true);
        if (invokeCancel)
        {
            cancelHandler?.Invoke();
        }
    }

    private void PositionOnDisplay(DisplayInfo display, bool activate)
    {
        if (!_isShowing)
        {
            ShowActivated = activate;
            Show();
            _isShowing = true;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var flags = activate
                ? Win32Interop.SWP_SHOWWINDOW
                : Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_SHOWWINDOW;
            Win32Interop.SetWindowPos(
                hwnd,
                Win32Interop.HWND_TOPMOST,
                (int)Math.Round(display.WorkArea.X),
                (int)Math.Round(display.WorkArea.Y),
                Math.Max(1, (int)Math.Round(display.WorkArea.Width)),
                Math.Max(1, (int)Math.Round(display.WorkArea.Height)),
                flags);
        }
    }

    private double GetDipScale(DisplayInfo display)
    {
        var dpi = display.DpiScale > 0.25 ? display.DpiScale : 1.0;
        if (ActualWidth > 10 && display.WorkArea.Width > 10)
        {
            return ActualWidth / display.WorkArea.Width;
        }
        return 1.0 / dpi;
    }

    private void DrawTileRect(
        GridRect rect,
        GridRect workArea,
        double scale,
        Color fill,
        Color stroke,
        double strokeThickness,
        string? label,
        Brush? labelBrush,
        Color? badgeFill = null)
    {
        var left = (rect.X - workArea.X) * scale;
        var top = (rect.Y - workArea.Y) * scale;
        var width = Math.Max(4, rect.Width * scale);
        var height = Math.Max(4, rect.Height * scale);

        var border = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(fill),
            BorderBrush = new SolidColorBrush(stroke),
            BorderThickness = new Thickness(strokeThickness),
        };

        if (!string.IsNullOrWhiteSpace(label) && labelBrush is not null && width >= 70 && height >= 36)
        {
            var text = new TextBlock
            {
                Text = label,
                Foreground = labelBrush,
                FontSize = badgeFill.HasValue ? 13 : 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };

            if (badgeFill.HasValue)
            {
                border.Child = new Border
                {
                    Background = new SolidColorBrush(badgeFill.Value),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 4, 10, 4),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = text,
                };
            }
            else
            {
                border.Child = text;
            }
        }

        Canvas.SetLeft(border, left);
        Canvas.SetTop(border, top);
        OverlayCanvas.Children.Add(border);
    }
}
