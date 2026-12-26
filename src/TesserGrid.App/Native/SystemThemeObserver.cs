using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace TesserGrid.App.Native;

internal sealed record ThemePalette(
    bool IsDark,
    Color Accent,
    Color WindowBackground,
    Color SurfaceBackground,
    Color SurfaceAltBackground,
    Color BorderColor,
    Color PrimaryText,
    Color SecondaryText,
    Color DangerColor);

internal static class SystemThemeObserver
{
    public static bool IsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0;
            }
        }
        catch
        {
            // Default to dark theme for modern Windows look
        }
        return true;
    }

    public static Color GetAccentColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgr)
            {
                var u = unchecked((uint)abgr);
                var r = (byte)(u & 0xFF);
                var g = (byte)((u >> 8) & 0xFF);
                var b = (byte)((u >> 16) & 0xFF);
                if (r + g + b > 24)
                {
                    return Color.FromRgb(r, g, b);
                }
            }
        }
        catch
        {
            // Fallback accent
        }
        return Color.FromRgb(0x3B, 0x82, 0xF6);
    }

    public static ThemePalette GetCurrentPalette()
    {
        var dark = IsDarkMode();
        var accent = GetAccentColor();
        return dark
            ? new ThemePalette(
                IsDark: true,
                Accent: accent,
                WindowBackground: Color.FromRgb(0x18, 0x1A, 0x20),
                SurfaceBackground: Color.FromRgb(0x22, 0x25, 0x2E),
                SurfaceAltBackground: Color.FromRgb(0x2A, 0x2E, 0x39),
                BorderColor: Color.FromRgb(0x3A, 0x3F, 0x4E),
                PrimaryText: Color.FromRgb(0xF4, 0xF6, 0xFA),
                SecondaryText: Color.FromRgb(0xA7, 0xB0, 0xC2),
                DangerColor: Color.FromRgb(0xEF, 0x44, 0x44))
            : new ThemePalette(
                IsDark: false,
                Accent: accent,
                WindowBackground: Color.FromRgb(0xF5, 0xF6, 0xFA),
                SurfaceBackground: Color.FromRgb(0xFF, 0xFF, 0xFF),
                SurfaceAltBackground: Color.FromRgb(0xED, 0xF0, 0xF6),
                BorderColor: Color.FromRgb(0xD2, 0xD8, 0xE3),
                PrimaryText: Color.FromRgb(0x17, 0x1A, 0x21),
                SecondaryText: Color.FromRgb(0x5B, 0x64, 0x76),
                DangerColor: Color.FromRgb(0xDC, 0x26, 0x26));
    }

    public static void ApplyWindowTitleBarTheme(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var dark = IsDarkMode() ? 1 : 0;
        try
        {
            Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows 10 builds
        }
    }
}
