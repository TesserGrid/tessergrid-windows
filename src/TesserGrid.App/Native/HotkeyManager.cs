using System.Windows.Interop;
using TesserGrid.Core.Models;

namespace TesserGrid.App.Native;

internal sealed class HotkeyManager : IDisposable
{
    private const int HotkeyIdBase = 0x4500;

    private readonly HwndSource _messageWindow;
    private readonly Dictionary<int, ShortcutAction> _idToAction = new();
    private readonly Dictionary<int, string> _idToWorkspaceId = new();
    private readonly Dictionary<int, string> _idToWorkspaceMoveId = new();
    private readonly Dictionary<int, string> _idToSpaceId = new();
    private readonly Dictionary<int, string> _idToSpaceMoveId = new();
    private readonly HashSet<ShortcutAction> _failedActions = [];
    private readonly HashSet<string> _failedWorkspaceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failedWorkspaceMoveIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failedSpaceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failedSpaceMoveIds = new(StringComparer.Ordinal);

    private IReadOnlyDictionary<ShortcutAction, ShortcutBinding> _currentBindings =
        new Dictionary<ShortcutAction, ShortcutBinding>();
    private IReadOnlyDictionary<string, ShortcutBinding> _currentWorkspaceBindings =
        new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, ShortcutBinding> _currentWorkspaceMoveBindings =
        new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, ShortcutBinding> _currentSpaceBindings =
        new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, ShortcutBinding> _currentSpaceMoveBindings =
        new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
    private bool _isPaused;
    private bool _disposed;

    public event Action<ShortcutAction>? ShortcutTriggered;
    public event Action<string>? WorkspaceShortcutTriggered;
    public event Action<string>? WorkspaceMoveShortcutTriggered;
    public event Action<string>? SpaceShortcutTriggered;
    public event Action<string>? SpaceMoveShortcutTriggered;

    public IReadOnlySet<ShortcutAction> FailedActions => _failedActions;
    public IReadOnlySet<string> FailedWorkspaceIds => _failedWorkspaceIds;
    public IReadOnlySet<string> FailedWorkspaceMoveIds => _failedWorkspaceMoveIds;
    public IReadOnlySet<string> FailedSpaceIds => _failedSpaceIds;
    public IReadOnlySet<string> FailedSpaceMoveIds => _failedSpaceMoveIds;

    public HotkeyManager()
    {
        var parameters = new HwndSourceParameters("TesserGridHotkeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
        };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);
    }

    public void ApplyBindings(
        IReadOnlyDictionary<ShortcutAction, ShortcutBinding> bindings,
        IReadOnlyDictionary<string, ShortcutBinding>? workspaceBindings = null,
        IReadOnlyDictionary<string, ShortcutBinding>? spaceBindings = null,
        IReadOnlyDictionary<string, ShortcutBinding>? workspaceMoveBindings = null,
        IReadOnlyDictionary<string, ShortcutBinding>? spaceMoveBindings = null)
    {
        _currentBindings = new Dictionary<ShortcutAction, ShortcutBinding>(bindings);
        _currentWorkspaceBindings = workspaceBindings is not null
            ? new Dictionary<string, ShortcutBinding>(workspaceBindings, StringComparer.Ordinal)
            : new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        _currentWorkspaceMoveBindings = workspaceMoveBindings is not null
            ? new Dictionary<string, ShortcutBinding>(workspaceMoveBindings, StringComparer.Ordinal)
            : new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        _currentSpaceBindings = spaceBindings is not null
            ? new Dictionary<string, ShortcutBinding>(spaceBindings, StringComparer.Ordinal)
            : new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);
        _currentSpaceMoveBindings = spaceMoveBindings is not null
            ? new Dictionary<string, ShortcutBinding>(spaceMoveBindings, StringComparer.Ordinal)
            : new Dictionary<string, ShortcutBinding>(StringComparer.Ordinal);

        if (!_isPaused)
        {
            ReRegisterAll();
        }
    }

    public void SetPaused(bool paused)
    {
        if (_isPaused == paused) return;
        _isPaused = paused;
        if (paused)
        {
            UnregisterAll();
        }
        else
        {
            ReRegisterAll();
        }
    }

    private void ReRegisterAll()
    {
        UnregisterAll();
        _failedActions.Clear();
        _failedWorkspaceIds.Clear();
        _failedWorkspaceMoveIds.Clear();
        _failedSpaceIds.Clear();
        _failedSpaceMoveIds.Clear();

        var hwnd = _messageWindow.Handle;
        if (hwnd == IntPtr.Zero) return;

        var nextId = HotkeyIdBase;
        foreach (var action in ShortcutCatalog.AllActions)
        {
            if (!_currentBindings.TryGetValue(action, out var binding)) continue;
            var vk = binding.ToWin32VirtualKey();
            var mods = binding.Modifiers.ToWin32Modifiers();
            if (vk == 0 || mods == 0)
            {
                _failedActions.Add(action);
                continue;
            }

            var id = nextId++;
            if (Win32Interop.RegisterHotKey(hwnd, id, mods | Win32Interop.MOD_NOREPEAT, vk))
            {
                _idToAction[id] = action;
            }
            else
            {
                _failedActions.Add(action);
            }
        }

        foreach (var (workspaceId, binding) in _currentWorkspaceBindings)
        {
            var vk = binding.ToWin32VirtualKey();
            var mods = binding.Modifiers.ToWin32Modifiers();
            if (vk == 0 || mods == 0)
            {
                _failedWorkspaceIds.Add(workspaceId);
                continue;
            }

            var id = nextId++;
            if (Win32Interop.RegisterHotKey(hwnd, id, mods | Win32Interop.MOD_NOREPEAT, vk))
            {
                _idToWorkspaceId[id] = workspaceId;
            }
            else
            {
                _failedWorkspaceIds.Add(workspaceId);
            }
        }

        foreach (var (spaceId, binding) in _currentSpaceBindings)
        {
            var vk = binding.ToWin32VirtualKey();
            var mods = binding.Modifiers.ToWin32Modifiers();
            if (vk == 0 || mods == 0)
            {
                _failedSpaceIds.Add(spaceId);
                continue;
            }

            var id = nextId++;
            if (Win32Interop.RegisterHotKey(hwnd, id, mods | Win32Interop.MOD_NOREPEAT, vk))
            {
                _idToSpaceId[id] = spaceId;
            }
            else
            {
                _failedSpaceIds.Add(spaceId);
            }
        }

        foreach (var (workspaceId, binding) in _currentWorkspaceMoveBindings)
        {
            var vk = binding.ToWin32VirtualKey();
            var mods = binding.Modifiers.ToWin32Modifiers();
            if (vk == 0 || mods == 0)
            {
                _failedWorkspaceMoveIds.Add(workspaceId);
                continue;
            }

            var id = nextId++;
            if (Win32Interop.RegisterHotKey(hwnd, id, mods | Win32Interop.MOD_NOREPEAT, vk))
            {
                _idToWorkspaceMoveId[id] = workspaceId;
            }
            else
            {
                _failedWorkspaceMoveIds.Add(workspaceId);
            }
        }

        foreach (var (spaceId, binding) in _currentSpaceMoveBindings)
        {
            var vk = binding.ToWin32VirtualKey();
            var mods = binding.Modifiers.ToWin32Modifiers();
            if (vk == 0 || mods == 0)
            {
                _failedSpaceMoveIds.Add(spaceId);
                continue;
            }

            var id = nextId++;
            if (Win32Interop.RegisterHotKey(hwnd, id, mods | Win32Interop.MOD_NOREPEAT, vk))
            {
                _idToSpaceMoveId[id] = spaceId;
            }
            else
            {
                _failedSpaceMoveIds.Add(spaceId);
            }
        }
    }

    private void UnregisterAll()
    {
        var hwnd = _messageWindow.Handle;
        if (hwnd != IntPtr.Zero)
        {
            foreach (var id in _idToAction.Keys) Win32Interop.UnregisterHotKey(hwnd, id);
            foreach (var id in _idToWorkspaceId.Keys) Win32Interop.UnregisterHotKey(hwnd, id);
            foreach (var id in _idToWorkspaceMoveId.Keys) Win32Interop.UnregisterHotKey(hwnd, id);
            foreach (var id in _idToSpaceId.Keys) Win32Interop.UnregisterHotKey(hwnd, id);
            foreach (var id in _idToSpaceMoveId.Keys) Win32Interop.UnregisterHotKey(hwnd, id);
        }
        _idToAction.Clear();
        _idToWorkspaceId.Clear();
        _idToWorkspaceMoveId.Clear();
        _idToSpaceId.Clear();
        _idToSpaceMoveId.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY && !_isPaused)
        {
            var id = wParam.ToInt32();
            if (_idToAction.TryGetValue(id, out var action))
            {
                handled = true;
                ShortcutTriggered?.Invoke(action);
            }
            else if (_idToWorkspaceId.TryGetValue(id, out var workspaceId))
            {
                handled = true;
                WorkspaceShortcutTriggered?.Invoke(workspaceId);
            }
            else if (_idToWorkspaceMoveId.TryGetValue(id, out var workspaceMoveId))
            {
                handled = true;
                WorkspaceMoveShortcutTriggered?.Invoke(workspaceMoveId);
            }
            else if (_idToSpaceId.TryGetValue(id, out var spaceId))
            {
                handled = true;
                SpaceShortcutTriggered?.Invoke(spaceId);
            }
            else if (_idToSpaceMoveId.TryGetValue(id, out var spaceMoveId))
            {
                handled = true;
                SpaceMoveShortcutTriggered?.Invoke(spaceMoveId);
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }
}
