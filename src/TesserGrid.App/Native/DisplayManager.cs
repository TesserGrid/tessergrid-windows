using System.Runtime.InteropServices;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.Native;

internal sealed class DisplayManager
{
    public IReadOnlyList<DisplayInfo> GetDisplays()
    {
        var list = new List<DisplayInfo>();
        var index = 0;

        Win32Interop.MonitorEnumProc callback = (IntPtr hMonitor, IntPtr _, ref Win32Interop.RECT _, IntPtr _) =>
        {
            var info = new Win32Interop.MONITORINFOEXW
            {
                cbSize = Marshal.SizeOf<Win32Interop.MONITORINFOEXW>(),
            };
            if (!Win32Interop.GetMonitorInfoW(hMonitor, ref info))
            {
                return true;
            }

            index++;
            var deviceName = (info.szDevice ?? string.Empty).Trim();
            var stableId = NormalizeDisplayId(deviceName, index);
            var friendlyName = ResolveMonitorName(deviceName, index);
            var isPrimary = (info.dwFlags & Win32Interop.MONITORINFOF_PRIMARY) != 0;

            var dpiScale = 1.0;
            try
            {
                if (Win32Interop.GetDpiForMonitor(hMonitor, Win32Interop.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX >= 48)
                {
                    dpiScale = dpiX / 96.0;
                }
            }
            catch
            {
                dpiScale = 1.0;
            }

            var frame = new GridRect(
                info.rcMonitor.Left,
                info.rcMonitor.Top,
                Math.Max(1, info.rcMonitor.Width),
                Math.Max(1, info.rcMonitor.Height));
            var workArea = new GridRect(
                info.rcWork.Left,
                info.rcWork.Top,
                Math.Max(1, info.rcWork.Width),
                Math.Max(1, info.rcWork.Height));

            list.Add(new DisplayInfo(stableId, friendlyName, isPrimary, frame, workArea, dpiScale));
            return true;
        };

        Win32Interop.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        return DisplayHelpers.OrderedDisplays(list);
    }

    private static string NormalizeDisplayId(string deviceName, int fallbackIndex)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return $"display-{fallbackIndex}";
        }
        // "\\.\DISPLAY1" -> "DISPLAY1"
        var clean = deviceName.TrimStart('\\', '.').Trim();
        return string.IsNullOrWhiteSpace(clean) ? $"display-{fallbackIndex}" : clean;
    }

    private static string ResolveMonitorName(string deviceName, int fallbackIndex)
    {
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var monitorDevice = new Win32Interop.DISPLAY_DEVICEW
            {
                cb = Marshal.SizeOf<Win32Interop.DISPLAY_DEVICEW>(),
            };
            if (Win32Interop.EnumDisplayDevicesW(deviceName, 0, ref monitorDevice, 0))
            {
                var desc = monitorDevice.DeviceString?.Trim();
                if (!string.IsNullOrWhiteSpace(desc) &&
                    !string.Equals(desc, "Generic PnP Monitor", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(desc, "Generic Non-PnP Monitor", StringComparison.OrdinalIgnoreCase))
                {
                    return desc;
                }
            }
        }
        return $"Display {fallbackIndex}";
    }
}
