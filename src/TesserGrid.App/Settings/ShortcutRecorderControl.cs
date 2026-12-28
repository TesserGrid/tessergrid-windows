using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TesserGrid.App.Native;
using TesserGrid.Core.Models;

namespace TesserGrid.App.Settings;

internal sealed class ShortcutRecorderControl : Button
{
    private static readonly SolidColorBrush IdleBackgroundBrush = CreateFrozenBrush(Color.FromRgb(0xEE, 0xF1, 0xF6));
    private static readonly SolidColorBrush IdleBorderBrush = CreateFrozenBrush(Color.FromRgb(0xC9, 0xD0, 0xDC));
    private static readonly SolidColorBrush AssignedForegroundBrush = CreateFrozenBrush(Color.FromRgb(0x17, 0x1A, 0x21));
    private static readonly SolidColorBrush UnassignedForegroundBrush = CreateFrozenBrush(Color.FromRgb(0x4B, 0x55, 0x63));
    private static readonly SolidColorBrush RecordingForegroundBrush = CreateFrozenBrush(Color.FromRgb(0x11, 0x18, 0x27));
    private static readonly Lazy<(SolidColorBrush Background, SolidColorBrush Border)> RecordingBrushes = new(() =>
    {
        var accent = SystemThemeObserver.GetAccentColor();
        return (
            CreateFrozenBrush(Color.FromArgb(40, accent.R, accent.G, accent.B)),
            CreateFrozenBrush(accent));
    });

    private ShortcutBinding? _binding;
    private bool _isRecording;

    public event Action<ShortcutBinding?>? BindingChanged;
    public event Action<bool>? RecordingStateChanged;

    public ShortcutBinding? Binding
    {
        get => _binding;
        set
        {
            _binding = value;
            UpdateVisuals();
        }
    }

    public ShortcutRecorderControl()
    {
        MinWidth = 155;
        Height = 28;
        Padding = new Thickness(10, 2, 10, 2);
        Cursor = Cursors.Hand;
        FontSize = 12;
        FontWeight = FontWeights.Medium;

        Click += (_, _) =>
        {
            if (_isRecording) StopRecording();
            else StartRecording();
        };
        LostKeyboardFocus += (_, _) => StopRecording();
        Unloaded += (_, _) => StopRecording();
        PreviewKeyDown += OnRecorderKeyDown;

        UpdateVisuals();
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void StartRecording()
    {
        _isRecording = true;
        RecordingStateChanged?.Invoke(true);
        Focus();
        UpdateVisuals();
    }

    private void StopRecording()
    {
        if (!_isRecording) return;
        _isRecording = false;
        RecordingStateChanged?.Invoke(false);
        UpdateVisuals();
    }

    private void OnRecorderKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isRecording) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Ignore lone modifier keys
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        if (key == Key.Escape)
        {
            StopRecording();
            return;
        }

        var mods = Win32Interop.GetCurrentModifiers();
        var scMods = new ShortcutModifiers(mods.Control, mods.Alt, mods.Shift, mods.Win);

        if ((key is Key.Back or Key.Delete) && !scMods.HasAny)
        {
            _binding = null;
            StopRecording();
            BindingChanged?.Invoke(null);
            return;
        }

        if (!scMods.HasAny)
        {
            // Require at least one modifier for global hotkeys
            return;
        }

        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        var keyName = ShortcutBinding.KeyNameFromWin32VirtualKey(vk);
        if (string.IsNullOrWhiteSpace(keyName))
        {
            return;
        }

        _binding = new ShortcutBinding(keyName, scMods);
        StopRecording();
        BindingChanged?.Invoke(_binding);
    }

    private void UpdateVisuals()
    {
        var highContrast = SystemParameters.HighContrast;
        if (_isRecording)
        {
            Content = "Press shortcut… (Esc)";
            AutomationProperties.SetHelpText(
                this,
                "Press a key combination with a modifier key, Escape to cancel, or Backspace to clear.");
            if (highContrast)
            {
                Background = SystemColors.HighlightBrush;
                BorderBrush = SystemColors.HighlightTextBrush;
                Foreground = SystemColors.HighlightTextBrush;
            }
            else
            {
                var (bg, border) = RecordingBrushes.Value;
                Background = bg;
                BorderBrush = border;
                Foreground = RecordingForegroundBrush;
            }
        }
        else
        {
            Content = _binding is not null ? _binding.FormatDisplay() : "Unassigned";
            AutomationProperties.SetHelpText(this, "Press Enter or Space to record a keyboard shortcut.");
            if (highContrast)
            {
                Background = SystemColors.ControlBrush;
                BorderBrush = SystemColors.ControlDarkBrush;
                Foreground = _binding is not null ? SystemColors.ControlTextBrush : SystemColors.GrayTextBrush;
            }
            else
            {
                Background = IdleBackgroundBrush;
                BorderBrush = IdleBorderBrush;
                Foreground = _binding is not null ? AssignedForegroundBrush : UnassignedForegroundBrush;
            }
        }
    }
}
