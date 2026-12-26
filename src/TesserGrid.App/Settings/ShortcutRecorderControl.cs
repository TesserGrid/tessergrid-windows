using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TesserGrid.App.Native;
using TesserGrid.Core.Models;

namespace TesserGrid.App.Settings;

internal sealed class ShortcutRecorderControl : Button
{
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
        PreviewKeyDown += OnRecorderKeyDown;

        UpdateVisuals();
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
        var accent = SystemThemeObserver.GetAccentColor();
        if (_isRecording)
        {
            Content = "Press shortcut… (Esc)";
            Background = new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B));
            BorderBrush = new SolidColorBrush(accent);
            Foreground = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27));
        }
        else
        {
            Content = _binding is not null ? _binding.FormatDisplay() : "Unassigned";
            Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF1, 0xF6));
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xD0, 0xDC));
            Foreground = new SolidColorBrush(_binding is not null
                ? Color.FromRgb(0x17, 0x1A, 0x21)
                : Color.FromRgb(0x6B, 0x72, 0x80));
        }
    }
}
