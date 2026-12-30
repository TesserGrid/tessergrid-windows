using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.Native;

internal sealed record RunningAppInfo(string AppId, string DisplayName);

internal sealed class WindowManager
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "Windows.UI.Core.CoreWindow",
        "MultitaskingViewFrame",
        "ForegroundStaging",
        "ApplicationManager_DesktopShellWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "Xaml_WindowedPopupClass",
    };

    private readonly uint _ownPid = (uint)Environment.ProcessId;

    public static string FormatWindowId(IntPtr hwnd) =>
        hwnd.ToInt64().ToString(CultureInfo.InvariantCulture);

    public static bool TryParseWindowId(string windowId, out IntPtr hwnd)
    {
        if (long.TryParse(windowId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) && val != 0)
        {
            hwnd = new IntPtr(val);
            return true;
        }
        hwnd = IntPtr.Zero;
        return false;
    }

    public ManagedWindowInfo? GetFocusedWindow()
    {
        var fg = Win32Interop.GetForegroundWindow();
        if (fg == IntPtr.Zero) return null;
        var root = Win32Interop.GetAncestor(fg, Win32Interop.GA_ROOT);
        if (root != IntPtr.Zero) fg = root;
        return InspectWindow(fg);
    }

    public ManagedWindowInfo? InspectWindow(IntPtr hwnd)
    {
        if (!IsManageableWindow(hwnd)) return null;
        var frame = GetVisualWindowFrame(hwnd);
        if (!frame.HasValue) return null;

        var appId = GetProcessAppId(hwnd);
        var title = Win32Interop.GetWindowTitle(hwnd);
        var style = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_STYLE);
        var isResizable = (style & Win32Interop.WS_THICKFRAME) != 0;

        return new ManagedWindowInfo(
            Id: FormatWindowId(hwnd),
            AppId: appId,
            Title: title,
            Frame: frame.Value,
            IsMovable: true,
            IsResizable: isResizable);
    }

    public GridRect? GetWindowFrame(string windowId) =>
        TryParseWindowId(windowId, out var hwnd) && Win32Interop.IsWindow(hwnd)
            ? GetVisualWindowFrame(hwnd)
            : null;

    /// <summary>
    /// Returns the visible DWM extended frame bounds (excluding Windows 10/11's invisible ~7px drop-shadow border).
    /// </summary>
    public GridRect? GetVisualWindowFrame(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32Interop.IsWindow(hwnd)) return null;

        if (Win32Interop.DwmGetWindowAttribute(
                hwnd,
                Win32Interop.DWMWA_EXTENDED_FRAME_BOUNDS,
                out Win32Interop.RECT dwmRect,
                Marshal.SizeOf<Win32Interop.RECT>()) == 0 &&
            dwmRect.Width > 0 && dwmRect.Height > 0)
        {
            return new GridRect(dwmRect.Left, dwmRect.Top, dwmRect.Width, dwmRect.Height);
        }

        if (Win32Interop.GetWindowRect(hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
        {
            return new GridRect(rect.Left, rect.Top, rect.Width, rect.Height);
        }
        return null;
    }

    /// <summary>
    /// Moves and resizes a window so its visible DWM frame matches <paramref name="targetVisualFrame"/> precisely,
    /// compensating for Windows 10/11 invisible drop-shadow borders and restoring maximized windows first.
    /// </summary>
    public bool SetWindowFrame(string windowId, GridRect targetVisualFrame, GridRect? constrainBounds = null)
    {
        if (!TryParseWindowId(windowId, out var hwnd) || !Win32Interop.IsWindow(hwnd)) return false;

        if (Win32Interop.IsZoomed(hwnd) || Win32Interop.IsIconic(hwnd))
        {
            Win32Interop.ShowWindow(hwnd, Win32Interop.SW_RESTORE);
        }

        var desired = targetVisualFrame.Standardized();
        if (constrainBounds.HasValue)
        {
            var b = constrainBounds.Value.Standardized();
            var w = Math.Min(desired.Width, b.Width);
            var h = Math.Min(desired.Height, b.Height);
            var x = Math.Clamp(desired.X, b.X, Math.Max(b.X, b.MaxX - w));
            var y = Math.Clamp(desired.Y, b.Y, Math.Max(b.Y, b.MaxY - h));
            desired = new GridRect(x, y, Math.Max(1, w), Math.Max(1, h));
        }

        var (padLeft, padTop, padRight, padBottom) = GetInvisibleBorderOffsets(hwnd);
        var setX = (int)Math.Round(desired.X - padLeft);
        var setY = (int)Math.Round(desired.Y - padTop);
        var setW = Math.Max(40, (int)Math.Round(desired.Width + padLeft + padRight));
        var setH = Math.Max(40, (int)Math.Round(desired.Height + padTop + padBottom));

        var ok = Win32Interop.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            setX,
            setY,
            setW,
            setH,
            Win32Interop.SWP_NOZORDER | Win32Interop.SWP_NOACTIVATE);

        if (!ok) return false;

        // Second pass for per-monitor DPI transitions (moving across monitors with different scale factors)
        var after = GetVisualWindowFrame(hwnd);
        if (after.HasValue && !GridRect.FramesAlign(after.Value, desired, tolerance: 3))
        {
            var (padL2, padT2, padR2, padB2) = GetInvisibleBorderOffsets(hwnd);
            Win32Interop.SetWindowPos(
                hwnd,
                IntPtr.Zero,
                (int)Math.Round(desired.X - padL2),
                (int)Math.Round(desired.Y - padT2),
                Math.Max(40, (int)Math.Round(desired.Width + padL2 + padR2)),
                Math.Max(40, (int)Math.Round(desired.Height + padT2 + padB2)),
                Win32Interop.SWP_NOZORDER | Win32Interop.SWP_NOACTIVATE);
        }

        return true;
    }

    public IReadOnlyList<ManagedWindowInfo> GetVisibleWindowsOnDisplay(DisplayInfo display)
    {
        var results = new List<ManagedWindowInfo>();
        var pidCache = new Dictionary<uint, string>();

        Win32Interop.EnumWindows((hwnd, _) =>
        {
            if (!IsManageableWindow(hwnd)) return true;
            var frame = GetVisualWindowFrame(hwnd);
            if (!frame.HasValue || frame.Value.Width < 80 || frame.Value.Height < 80) return true;

            var center = new GridPoint(frame.Value.MidX, frame.Value.MidY);
            var inter = display.Frame.Intersect(frame.Value);
            var overlapsMajority = inter.HasValue && inter.Value.Area >= frame.Value.Area * 0.45;
            if (!display.Frame.Contains(center) && !overlapsMajority) return true;

            var style = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_STYLE);
            var isResizable = (style & Win32Interop.WS_THICKFRAME) != 0;
            if (!isResizable) return true;

            var appId = GetProcessAppId(hwnd, pidCache);
            var title = Win32Interop.GetWindowTitle(hwnd);
            results.Add(new ManagedWindowInfo(
                Id: FormatWindowId(hwnd),
                AppId: appId,
                Title: title,
                Frame: frame.Value,
                IsMovable: true,
                IsResizable: true));
            return true;
        }, IntPtr.Zero);

        return results;
    }

    /// <summary>
    /// Returns all visible, resizable, standard top-level windows across all monitors in front-to-back Z-order,
    /// excluding dialogs, modal frames, owned floating utility windows, tool windows, and cloaked windows.
    /// </summary>
    public IReadOnlyList<ManagedWindowInfo> GetAutomaticTilingCandidates()
    {
        var results = new List<ManagedWindowInfo>();
        var pidCache = new Dictionary<uint, string>();

        Win32Interop.EnumWindows((hwnd, _) =>
        {
            if (!IsStandardAutomaticTilingWindow(hwnd)) return true;
            var frame = GetVisualWindowFrame(hwnd);
            if (!frame.HasValue || frame.Value.Width < 80 || frame.Value.Height < 80) return true;

            var appId = GetProcessAppId(hwnd, pidCache);
            var title = Win32Interop.GetWindowTitle(hwnd);
            results.Add(new ManagedWindowInfo(
                Id: FormatWindowId(hwnd),
                AppId: appId,
                Title: title,
                Frame: frame.Value,
                IsMovable: true,
                IsResizable: true));
            return true;
        }, IntPtr.Zero);

        return results;
    }

    /// <summary>
    /// Fast pre-filter for WinEvent lifecycle notifications so child controls, tooltips, dialogs,
    /// and shell popups never trigger automatic-tiling storms.
    /// </summary>
    public bool IsTopLevelStandardCandidateForEvent(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32Interop.IsWindow(hwnd)) return false;
        if (hwnd == Win32Interop.GetShellWindow()) return false;
        if (Win32Interop.GetAncestor(hwnd, Win32Interop.GA_ROOT) != hwnd) return false;

        Win32Interop.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == _ownPid) return false;

        var style = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_STYLE);
        if ((style & Win32Interop.WS_CHILD) != 0 || (style & Win32Interop.WS_DISABLED) != 0) return false;

        var exStyle = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE);
        if ((exStyle & Win32Interop.WS_EX_TOOLWINDOW) != 0) return false;
        if ((exStyle & Win32Interop.WS_EX_DLGMODALFRAME) != 0) return false;
        if (Win32Interop.GetWindow(hwnd, Win32Interop.GW_OWNER) != IntPtr.Zero &&
            (exStyle & Win32Interop.WS_EX_APPWINDOW) == 0)
        {
            return false;
        }
        if ((style & Win32Interop.WS_POPUP) != 0 &&
            (style & Win32Interop.WS_CAPTION) == 0 &&
            (exStyle & Win32Interop.WS_EX_APPWINDOW) == 0)
        {
            return false;
        }

        var className = Win32Interop.GetWindowClassName(hwnd);
        if (IgnoredClasses.Contains(className) || string.Equals(className, "#32770", StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    private bool IsStandardAutomaticTilingWindow(IntPtr hwnd)
    {
        if (!IsManageableWindow(hwnd)) return false;
        if (Win32Interop.GetAncestor(hwnd, Win32Interop.GA_ROOT) != hwnd) return false;

        var style = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_STYLE);
        if ((style & Win32Interop.WS_THICKFRAME) == 0) return false;

        var exStyle = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE);
        if ((exStyle & Win32Interop.WS_EX_DLGMODALFRAME) != 0) return false;
        if (Win32Interop.GetWindow(hwnd, Win32Interop.GW_OWNER) != IntPtr.Zero &&
            (exStyle & Win32Interop.WS_EX_APPWINDOW) == 0)
        {
            return false;
        }
        if ((style & Win32Interop.WS_POPUP) != 0 &&
            (style & Win32Interop.WS_CAPTION) == 0 &&
            (exStyle & Win32Interop.WS_EX_APPWINDOW) == 0)
        {
            return false;
        }

        var className = Win32Interop.GetWindowClassName(hwnd);
        if (string.Equals(className, "#32770", StringComparison.Ordinal)) return false;

        return true;
    }

    /// <summary>
    /// Brings <paramref name="windowId"/> to the foreground and waits briefly for Windows to settle
    /// foreground focus, using <c>AttachThreadInput</c> fallback when direct <c>SetForegroundWindow</c>
    /// is blocked by foreground lock rules.
    /// </summary>
    public async Task<bool> FocusWindowAsync(string windowId, CancellationToken cancellationToken = default)
    {
        if (!TryParseWindowId(windowId, out var hwnd) ||
            !Win32Interop.IsWindow(hwnd) ||
            !Win32Interop.IsWindowVisible(hwnd))
        {
            return false;
        }

        if (Win32Interop.IsIconic(hwnd))
        {
            Win32Interop.ShowWindow(hwnd, Win32Interop.SW_RESTORE);
        }

        TryActivateWindow(hwnd);

        for (var attempt = 0; attempt <= 8; attempt++)
        {
            if (attempt > 0)
            {
                try
                {
                    await Task.Delay(40, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }
            if (cancellationToken.IsCancellationRequested || !Win32Interop.IsWindow(hwnd))
            {
                return false;
            }
            if (IsWindowForeground(hwnd))
            {
                return true;
            }
            if (attempt == 2)
            {
                TryActivateWindow(hwnd);
            }
        }

        return IsWindowForeground(hwnd);
    }

    private static void TryActivateWindow(IntPtr hwnd)
    {
        Win32Interop.AllowSetForegroundWindow(Win32Interop.ASFW_ANY);
        Win32Interop.BringWindowToTop(hwnd);
        Win32Interop.SetForegroundWindow(hwnd);
        if (IsWindowForeground(hwnd)) return;

        var currentThread = Win32Interop.GetCurrentThreadId();
        var fg = Win32Interop.GetForegroundWindow();
        var fgThread = fg != IntPtr.Zero ? Win32Interop.GetWindowThreadProcessId(fg, out _) : 0;
        var targetThread = Win32Interop.GetWindowThreadProcessId(hwnd, out _);

        var attachedToFg = fgThread != 0 && fgThread != currentThread &&
                           Win32Interop.AttachThreadInput(currentThread, fgThread, true);
        var attachedToTarget = targetThread != 0 && targetThread != currentThread && targetThread != fgThread &&
                               Win32Interop.AttachThreadInput(currentThread, targetThread, true);
        try
        {
            Win32Interop.BringWindowToTop(hwnd);
            Win32Interop.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachedToTarget) Win32Interop.AttachThreadInput(currentThread, targetThread, false);
            if (attachedToFg) Win32Interop.AttachThreadInput(currentThread, fgThread, false);
        }
    }

    private static bool IsWindowForeground(IntPtr targetHwnd)
    {
        var fg = Win32Interop.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (fg == targetHwnd) return true;
        var root = Win32Interop.GetAncestor(fg, Win32Interop.GA_ROOT);
        return root == targetHwnd;
    }

    public IReadOnlyList<RunningAppInfo> GetRunningExternalApps()
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pidCache = new Dictionary<uint, string>();

        Win32Interop.EnumWindows((hwnd, _) =>
        {
            if (!IsManageableWindow(hwnd)) return true;
            var appId = GetProcessAppId(hwnd, pidCache);
            if (string.IsNullOrWhiteSpace(appId)) return true;
            if (!seen.ContainsKey(appId))
            {
                var displayName = Path.GetFileNameWithoutExtension(appId);
                if (string.IsNullOrWhiteSpace(displayName)) displayName = appId;
                seen[appId] = displayName;
            }
            return true;
        }, IntPtr.Zero);

        return seen
            .Select(kv => new RunningAppInfo(kv.Key, kv.Value))
            .OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Restores and brings windows matching <paramref name="assignedAppIds"/> to the foreground,
    /// and optionally minimizes other non-excluded regular windows when <paramref name="hideOtherApps"/> is true.
    /// </summary>
    public void ApplyWorkspaceAppVisibility(
        IReadOnlySet<string> assignedAppIds,
        bool hideOtherApps,
        IReadOnlySet<string> excludedAppIds)
    {
        var assignedLower = new HashSet<string>(
            assignedAppIds.Select(s => s.Trim()).Where(s => s.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        var excludedLower = new HashSet<string>(
            excludedAppIds.Select(s => s.Trim()).Where(s => s.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        if (assignedLower.Count == 0) return;

        var pidCache = new Dictionary<uint, string>();
        var assignedWindows = new List<IntPtr>();
        var windowsToMinimize = new List<IntPtr>();

        Win32Interop.EnumWindows((hwnd, _) =>
        {
            if (!IsWorkspaceCandidateWindow(hwnd)) return true;
            var appId = GetProcessAppId(hwnd, pidCache);
            if (string.IsNullOrWhiteSpace(appId)) return true;

            if (assignedLower.Contains(appId))
            {
                assignedWindows.Add(hwnd);
            }
            else if (hideOtherApps && !excludedLower.Contains(appId))
            {
                if (!Win32Interop.IsIconic(hwnd) && !IsCloakedWindow(hwnd))
                {
                    windowsToMinimize.Add(hwnd);
                }
            }
            return true;
        }, IntPtr.Zero);

        // Never minimize all windows on the desktop if none of the workspace's assigned apps are running
        if (assignedWindows.Count == 0) return;

        for (var i = 0; i < assignedWindows.Count; i++)
        {
            var hwnd = assignedWindows[i];
            if (Win32Interop.IsIconic(hwnd))
            {
                Win32Interop.ShowWindowAsync(hwnd, Win32Interop.SW_RESTORE);
            }
            if (i == 0)
            {
                Win32Interop.SetForegroundWindow(hwnd);
            }
            else
            {
                Win32Interop.SetWindowPos(
                    hwnd,
                    Win32Interop.HWND_TOP,
                    0,
                    0,
                    0,
                    0,
                    Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_ASYNCWINDOWPOS);
            }
        }

        foreach (var hwnd in windowsToMinimize)
        {
            Win32Interop.ShowWindowAsync(hwnd, Win32Interop.SW_MINIMIZE);
        }
    }

    private bool IsWorkspaceCandidateWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32Interop.IsWindow(hwnd)) return false;
        if (hwnd == Win32Interop.GetShellWindow()) return false;
        if (!Win32Interop.IsWindowVisible(hwnd)) return false;

        Win32Interop.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == _ownPid) return false;

        var style = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_STYLE);
        if ((style & Win32Interop.WS_CHILD) != 0 || (style & Win32Interop.WS_DISABLED) != 0) return false;

        var exStyle = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE);
        if ((exStyle & Win32Interop.WS_EX_TOOLWINDOW) != 0) return false;

        var isIconic = Win32Interop.IsIconic(hwnd);
        if (!isIconic)
        {
            if (IsCloakedWindow(hwnd)) return false;
            if (Win32Interop.GetWindowRect(hwnd, out var rect) && (rect.Width <= 0 || rect.Height <= 0))
            {
                return false;
            }
        }

        var className = Win32Interop.GetWindowClassName(hwnd);
        if (IgnoredClasses.Contains(className)) return false;

        return true;
    }

    private static bool IsCloakedWindow(IntPtr hwnd) =>
        Win32Interop.DwmGetWindowAttribute(hwnd, Win32Interop.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 &&
        cloaked != 0;

    public bool IsManageableWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32Interop.IsWindow(hwnd)) return false;
        if (hwnd == Win32Interop.GetShellWindow()) return false;
        if (!Win32Interop.IsWindowVisible(hwnd) || Win32Interop.IsIconic(hwnd)) return false;

        Win32Interop.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == _ownPid) return false;

        var style = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_STYLE);
        if ((style & Win32Interop.WS_CHILD) != 0 || (style & Win32Interop.WS_DISABLED) != 0) return false;

        var exStyle = Win32Interop.GetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE);
        if ((exStyle & Win32Interop.WS_EX_TOOLWINDOW) != 0) return false;

        // Skip cloaked UWP/virtual-desktop-hidden windows
        if (Win32Interop.DwmGetWindowAttribute(hwnd, Win32Interop.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 &&
            cloaked != 0)
        {
            return false;
        }

        var className = Win32Interop.GetWindowClassName(hwnd);
        if (IgnoredClasses.Contains(className)) return false;

        return true;
    }

    private static (double Left, double Top, double Right, double Bottom) GetInvisibleBorderOffsets(IntPtr hwnd)
    {
        if (!Win32Interop.GetWindowRect(hwnd, out var winRect))
        {
            return (0, 0, 0, 0);
        }
        if (Win32Interop.DwmGetWindowAttribute(
                hwnd,
                Win32Interop.DWMWA_EXTENDED_FRAME_BOUNDS,
                out Win32Interop.RECT dwmRect,
                Marshal.SizeOf<Win32Interop.RECT>()) != 0)
        {
            return (0, 0, 0, 0);
        }

        var left = Math.Clamp(dwmRect.Left - winRect.Left, 0, 32);
        var top = Math.Clamp(dwmRect.Top - winRect.Top, 0, 32);
        var right = Math.Clamp(winRect.Right - dwmRect.Right, 0, 32);
        var bottom = Math.Clamp(winRect.Bottom - dwmRect.Bottom, 0, 32);
        return (left, top, right, bottom);
    }

    private static string GetProcessAppId(IntPtr hwnd, Dictionary<uint, string>? pidCache = null)
    {
        Win32Interop.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid != 0)
        {
            if (pidCache is not null && pidCache.TryGetValue(pid, out var cached))
            {
                return cached;
            }

            var exeName = Win32Interop.QueryProcessExecutableName(pid);
            if (!string.IsNullOrWhiteSpace(exeName))
            {
                pidCache?.TryAdd(pid, exeName);
                return exeName;
            }

            try
            {
                using var proc = Process.GetProcessById((int)pid);
                if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                {
                    var fallbackName = proc.ProcessName + ".exe";
                    pidCache?.TryAdd(pid, fallbackName);
                    return fallbackName;
                }
            }
            catch
            {
                // Elevated or protected process — fallback to window class name
            }
        }
        return Win32Interop.GetWindowClassName(hwnd);
    }
}
