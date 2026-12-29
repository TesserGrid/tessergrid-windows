using System.Runtime.InteropServices;
using Microsoft.Win32;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.Native;

internal sealed class VirtualDesktopManager
{
    private const string VirtualDesktopsRegPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
    private const string FallbackDesktopId = "desktop-1";

    [ComImport, Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")]
    private class VirtualDesktopManagerCom { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
    private interface IVirtualDesktopManager
    {
        [PreserveSig]
        int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool onCurrentDesktop);

        [PreserveSig]
        int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);

        [PreserveSig]
        int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
    }

    private readonly IVirtualDesktopManager? _comManager;
    private readonly object _switchLock = new();
    private CancellationTokenSource? _pendingSwitchCts;

    public VirtualDesktopManager()
    {
        try
        {
            _comManager = (IVirtualDesktopManager)new VirtualDesktopManagerCom();
        }
        catch
        {
            _comManager = null;
        }
    }

    public IReadOnlyList<WorkspaceInfo> GetWorkspaces()
    {
        var desktopGuids = ReadDesktopGuidsFromRegistry();
        var currentGuid = TryGetCurrentDesktopGuid();

        if (desktopGuids.Count == 0)
        {
            var id = currentGuid.HasValue ? FormatGuid(currentGuid.Value) : FallbackDesktopId;
            return [new WorkspaceInfo(id, 1, "Desktop 1", IsCurrent: true)];
        }

        var result = new List<WorkspaceInfo>(desktopGuids.Count);
        for (var i = 0; i < desktopGuids.Count; i++)
        {
            var g = desktopGuids[i];
            var name = ReadDesktopName(g) ?? $"Desktop {i + 1}";
            var isCurrent = currentGuid.HasValue ? g == currentGuid.Value : i == 0;
            result.Add(new WorkspaceInfo(FormatGuid(g), i + 1, name, isCurrent));
        }

        if (!result.Any(w => w.IsCurrent) && result.Count > 0)
        {
            result[0] = result[0] with { IsCurrent = true };
        }
        return result;
    }

    public WorkspaceInfo? GetActiveWorkspace()
    {
        var all = GetWorkspaces();
        return all.FirstOrDefault(w => w.IsCurrent) ?? all.FirstOrDefault();
    }

    public bool SwitchToWorkspace(string spaceId)
    {
        var all = GetWorkspaces();
        var targetIdx = -1;
        var currentIdx = -1;
        for (var i = 0; i < all.Count; i++)
        {
            if (string.Equals(all[i].Id, spaceId, StringComparison.OrdinalIgnoreCase))
            {
                targetIdx = i;
            }
            if (all[i].IsCurrent)
            {
                currentIdx = i;
            }
        }
        if (targetIdx < 0) return false;
        if (currentIdx < 0) currentIdx = 0;
        if (targetIdx == currentIdx) return true;

        var moveRight = targetIdx > currentIdx;
        var steps = Math.Abs(targetIdx - currentIdx);

        CancellationTokenSource cts;
        lock (_switchLock)
        {
            _pendingSwitchCts?.Cancel();
            _pendingSwitchCts?.Dispose();
            cts = new CancellationTokenSource();
            _pendingSwitchCts = cts;
        }

        // Pace desktop switches off the UI thread so conflicting Alt/Shift keys can release
        // and Explorer processes each Win+Ctrl+Arrow step reliably.
        _ = ExecuteDesktopSwitchStepsAsync(moveRight, steps, cts.Token);
        return true;
    }

    public bool MoveWindowToWorkspace(IntPtr hwnd, string spaceId, bool follow)
    {
        if (_comManager is null || hwnd == IntPtr.Zero || !Win32Interop.IsWindow(hwnd)) return false;
        if (!Guid.TryParse(spaceId, out var targetGuid) || targetGuid == Guid.Empty) return false;

        try
        {
            var hr = _comManager.MoveWindowToDesktop(hwnd, ref targetGuid);
            if (hr != 0) return false;
        }
        catch
        {
            return false;
        }

        if (follow)
        {
            SwitchToWorkspace(spaceId);
        }
        return true;
    }

    private static async Task ExecuteDesktopSwitchStepsAsync(bool moveRight, int steps, CancellationToken ct)
    {
        try
        {
            var waitedMs = 0;
            while (Win32Interop.HasConflictingDesktopSwitchModifiersDown() && waitedMs < 400)
            {
                await Task.Delay(25, ct);
                waitedMs += 25;
            }

            for (var s = 0; s < steps; s++)
            {
                ct.ThrowIfCancellationRequested();
                if (!Win32Interop.SendVirtualDesktopStep(moveRight))
                {
                    break;
                }
                if (s + 1 < steps)
                {
                    await Task.Delay(90, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer desktop switch request
        }
    }

    public string? GetWindowWorkspaceId(IntPtr hwnd)
    {
        if (_comManager is null || hwnd == IntPtr.Zero) return null;
        try
        {
            var hr = _comManager.GetWindowDesktopId(hwnd, out var guid);
            if (hr == 0 && guid != Guid.Empty)
            {
                return FormatGuid(guid);
            }
        }
        catch
        {
            // Ignore COM failures on shell/system windows
        }
        return null;
    }

    private Guid? TryGetCurrentDesktopGuid()
    {
        // First try the foreground window via official IVirtualDesktopManager COM API
        if (_comManager is not null)
        {
            var fg = Win32Interop.GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                try
                {
                    if (_comManager.IsWindowOnCurrentVirtualDesktop(fg, out var onCurrent) == 0 &&
                        onCurrent &&
                        _comManager.GetWindowDesktopId(fg, out var guid) == 0 &&
                        guid != Guid.Empty)
                    {
                        return guid;
                    }
                }
                catch
                {
                    // Fall through to registry
                }
            }
        }

        // Fallback to Explorer's CurrentVirtualDesktop registry value (Windows 10/11)
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(VirtualDesktopsRegPath);
            if (key?.GetValue("CurrentVirtualDesktop") is byte[] bytes && bytes.Length == 16)
            {
                var g = new Guid(bytes);
                if (g != Guid.Empty) return g;
            }
        }
        catch
        {
            // Ignore registry access issues
        }

        return null;
    }

    private static List<Guid> ReadDesktopGuidsFromRegistry()
    {
        var list = new List<Guid>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(VirtualDesktopsRegPath);
            if (key?.GetValue("VirtualDesktopIDs") is byte[] bytes && bytes.Length >= 16)
            {
                var count = bytes.Length / 16;
                for (var i = 0; i < count; i++)
                {
                    var slice = new byte[16];
                    Array.Copy(bytes, i * 16, slice, 0, 16);
                    var g = new Guid(slice);
                    if (g != Guid.Empty) list.Add(g);
                }
            }
        }
        catch
        {
            // Fallback to single desktop
        }
        return list;
    }

    private static string? ReadDesktopName(Guid guid)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{VirtualDesktopsRegPath}\Desktops\{{{guid:D}}}");
            var name = key?.GetValue("Name") as string;
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static string FormatGuid(Guid guid) => guid.ToString("D").ToLowerInvariant();
}
