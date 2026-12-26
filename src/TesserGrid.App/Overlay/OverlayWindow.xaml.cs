using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using TesserGrid.App.Native;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Models;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.Overlay;

public partial class OverlayWindow : Window
{
    private readonly DispatcherTimer _autoHideTimer;
    private bool _isShowing;

    public OverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;

        _autoHideTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _autoHideTimer.Tick += (_, _) => HideOverlay();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var exStyle = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE);
        exStyle |= Win32Interop.WS_EX_TRANSPARENT | Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE;
        Win32Interop.SetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE, exStyle);
    }

    public void ShowDragOverlay(OverlayState state)
    {
        _autoHideTimer.Stop();
        PositionOnDisplay(state.Display);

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
            ? "Sweeping multi-tile span — release to snap • Right-click to cancel"
            : $"Release to snap • Hold {state.SweepModifierLabel} to sweep across tiles • Right-click to cancel";
        HudSubtitleText.Visibility = Visibility.Visible;
        HudPill.Visibility = Visibility.Visible;
    }

    public void FlashSnapFeedback(DisplayInfo display, GridLayout layout, SnapTarget target)
    {
        _autoHideTimer.Stop();
        PositionOnDisplay(display);

        var accent = SystemThemeObserver.GetAccentColor();
        var workArea = display.WorkArea;
        var scale = GetDipScale(display);

        OverlayCanvas.Children.Clear();
        HudPill.Visibility = Visibility.Collapsed;

        // Subtle outlines of all tiles so user sees the grid context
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

        // Bright highlight of snapped target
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
        _autoHideTimer.Stop();
        PositionOnDisplay(display);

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
        _autoHideTimer.Stop();
        if (!_isShowing) return;
        _isShowing = false;
        OverlayCanvas.Children.Clear();
        HudPill.Visibility = Visibility.Collapsed;
        Hide();
    }

    private void PositionOnDisplay(DisplayInfo display)
    {
        if (!_isShowing)
        {
            Show();
            _isShowing = true;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32Interop.SetWindowPos(
                hwnd,
                Win32Interop.HWND_TOPMOST,
                (int)Math.Round(display.WorkArea.X),
                (int)Math.Round(display.WorkArea.Y),
                Math.Max(1, (int)Math.Round(display.WorkArea.Width)),
                Math.Max(1, (int)Math.Round(display.WorkArea.Height)),
                Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_SHOWWINDOW);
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
