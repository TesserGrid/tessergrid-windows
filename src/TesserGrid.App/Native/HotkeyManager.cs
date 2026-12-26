using System.Windows.Interop;
using TesserGrid.Core.Models;

namespace TesserGrid.App.Native;

internal sealed class HotkeyManager : IDisposable
{
    private const int HotkeyIdBase = 0x4500;

    private readonly HwndSource _messageWindow;
    private readonly Dictionary<int, ShortcutAction> _idToAction = new();
    private readonly HashSet<ShortcutAction> _failedActions = [];
    private IReadOnlyDictionary<ShortcutAction, ShortcutBinding> _currentBindings =
        new Dictionary<ShortcutAction, ShortcutBinding>();
    private bool _isPaused;
    private bool _disposed;

    public event Action<ShortcutAction>? ShortcutTriggered;

    public IReadOnlySet<ShortcutAction> FailedActions => _failedActions;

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

    public void ApplyBindings(IReadOnlyDictionary<ShortcutAction, ShortcutBinding> bindings)
    {
        _currentBindings = new Dictionary<ShortcutAction, ShortcutBinding>(bindings);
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
    }

    private void UnregisterAll()
    {
        var hwnd = _messageWindow.Handle;
        if (hwnd != IntPtr.Zero)
        {
            foreach (var id in _idToAction.Keys)
            {
                Win32Interop.UnregisterHotKey(hwnd, id);
            }
        }
        _idToAction.Clear();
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
