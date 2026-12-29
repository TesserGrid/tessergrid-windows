using Microsoft.Win32;
using System.Windows.Threading;
using TesserGrid.Core.Geometry;
using TesserGrid.Core.Runtime;

namespace TesserGrid.App.Native;

internal sealed class DragMonitor : IDisposable
{
    private enum GrabMode
    {
        None,
        Pending,
        Move,
        Resize,
        Cancelled,
    }

    private readonly TesserGridController _controller;
    private readonly WindowManager _windowManager;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _pollTimer;

    // Keep delegates rooted so GC never collects them while hooked
    private readonly Win32Interop.WinEventDelegate _moveSizeCallback;
    private readonly Win32Interop.WinEventDelegate _destroyCallback;
    private readonly Win32Interop.WinEventDelegate _showCallback;

    private IntPtr _moveSizeHook;
    private IntPtr _locationHook;
    private IntPtr _destroyHook;
    private IntPtr _showHook;

    private IntPtr _activeHwnd;
    private ManagedWindowInfo? _activeWindow;
    private GridRect _initialFrame;
    private GrabMode _mode = GrabMode.None;
    private bool _disposed;

    public event Action? StateChanged;

    public DragMonitor(TesserGridController controller, WindowManager windowManager, Dispatcher dispatcher)
    {
        _controller = controller;
        _windowManager = windowManager;
        _dispatcher = dispatcher;

        _pollTimer = new DispatcherTimer(DispatcherPriority.Render, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _pollTimer.Tick += OnPollTick;

        _moveSizeCallback = OnWinEvent;
        _destroyCallback = OnDestroyEvent;
        _showCallback = OnWindowShownEvent;
    }

    public void Start()
    {
        if (_moveSizeHook != IntPtr.Zero) return;

        var flags = Win32Interop.WINEVENT_OUTOFCONTEXT | Win32Interop.WINEVENT_SKIPOWNPROCESS;
        _moveSizeHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_SYSTEM_MOVESIZESTART,
            Win32Interop.EVENT_SYSTEM_MOVESIZEEND,
            IntPtr.Zero,
            _moveSizeCallback,
            0,
            0,
            flags);

        _locationHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_OBJECT_LOCATIONCHANGE,
            Win32Interop.EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _moveSizeCallback,
            0,
            0,
            flags);

        _destroyHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_OBJECT_DESTROY,
            Win32Interop.EVENT_OBJECT_DESTROY,
            IntPtr.Zero,
            _destroyCallback,
            0,
            0,
            flags);

        _showHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_OBJECT_SHOW,
            Win32Interop.EVENT_OBJECT_SHOW,
            IntPtr.Zero,
            _showCallback,
            0,
            0,
            flags);

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
            {
                _controller.RealignAllDisplays();
            }
        });
    }

    private void OnWindowShownEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero || idObject != Win32Interop.OBJID_WINDOW || idChild != 0) return;
        if (_controller.WindowRules.Count == 0 || _controller.IsPaused) return;

        _dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(120);
            if (_disposed || _controller.IsPaused || !Win32Interop.IsWindow(hwnd)) return;
            var root = Win32Interop.GetAncestor(hwnd, Win32Interop.GA_ROOT);
            if (root != IntPtr.Zero) hwnd = root;
            var info = _windowManager.InspectWindow(hwnd);
            if (info is not null)
            {
                _controller.ApplyMatchingRuleToWindow(info);
            }
        });
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero) return;

        if (eventType == Win32Interop.EVENT_SYSTEM_MOVESIZESTART)
        {
            _dispatcher.BeginInvoke(() => HandleMoveSizeStart(hwnd));
        }
        else if (eventType == Win32Interop.EVENT_SYSTEM_MOVESIZEEND)
        {
            _dispatcher.BeginInvoke(() => HandleMoveSizeEnd(hwnd));
        }
        else if (eventType == Win32Interop.EVENT_OBJECT_LOCATIONCHANGE &&
                 idObject == Win32Interop.OBJID_WINDOW &&
                 hwnd == _activeHwnd &&
                 _mode != GrabMode.None)
        {
            _dispatcher.BeginInvoke(HandleLiveUpdate);
        }
    }

    private void OnDestroyEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero || idObject != Win32Interop.OBJID_WINDOW) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (hwnd == _activeHwnd)
            {
                ResetGrab();
            }
            _controller.OnWindowClosed(WindowManager.FormatWindowId(hwnd));
        });
    }

    private void HandleMoveSizeStart(IntPtr hwnd)
    {
        if (_controller.IsGridEditorOpen) return;

        var root = Win32Interop.GetAncestor(hwnd, Win32Interop.GA_ROOT);
        if (root != IntPtr.Zero) hwnd = root;

        var info = _windowManager.InspectWindow(hwnd);
        if (info is null || _controller.IsAppExcluded(info.AppId))
        {
            ResetGrab();
            return;
        }

        _activeHwnd = hwnd;
        _activeWindow = info;
        _initialFrame = info.Frame;
        _mode = GrabMode.Pending;
        _pollTimer.Start();
    }

    private void OnPollTick(object? sender, EventArgs e)
    {
        HandleLiveUpdate();
    }

    private void HandleLiveUpdate()
    {
        if (_mode == GrabMode.None || _mode == GrabMode.Cancelled || _activeWindow is null || _activeHwnd == IntPtr.Zero)
        {
            return;
        }

        if (!Win32Interop.IsWindow(_activeHwnd))
        {
            ResetGrab();
            return;
        }

        var currentFrame = _windowManager.GetVisualWindowFrame(_activeHwnd);
        if (!currentFrame.HasValue) return;

        var mods = Win32Interop.GetCurrentModifiers();

        // Right-click or Escape cancels active drag-to-snap overlay while keeping drag session alive
        if (_mode == GrabMode.Move &&
            (Win32Interop.IsKeyDown(Win32Interop.VK_RBUTTON) || Win32Interop.IsKeyDown(Win32Interop.VK_ESCAPE)))
        {
            _controller.CancelActiveDragOverlay();
            _mode = GrabMode.Cancelled;
            return;
        }

        if (_mode == GrabMode.Pending)
        {
            var dx = Math.Abs(currentFrame.Value.X - _initialFrame.X);
            var dy = Math.Abs(currentFrame.Value.Y - _initialFrame.Y);
            var dw = Math.Abs(currentFrame.Value.Width - _initialFrame.Width);
            var dh = Math.Abs(currentFrame.Value.Height - _initialFrame.Height);

            if (LinkedResizeCalculator.IsAnchoredEdgeResize(_initialFrame, currentFrame.Value))
            {
                _mode = GrabMode.Resize;
                if (_controller.BeginResizeDrag(_activeWindow, mods))
                {
                    _controller.UpdateResizeDrag(currentFrame.Value, mods);
                }
                return;
            }

            if (dx > 1.5 || dy > 1.5 || (dw <= 1.5 && dh <= 1.5 && DisplayHelpers.IsTriggerActive(_controller.State.Settings.DragTrigger, mods)))
            {
                // Classify as move if position moved or user is explicitly holding the non-None drag trigger
                if (dx > 1.5 || dy > 1.5 || _controller.State.Settings.DragTrigger != Core.Models.DragTriggerModifier.None)
                {
                    _mode = GrabMode.Move;
                    _controller.BeginMoveDrag(_activeWindow);
                }
            }
        }

        if (_mode == GrabMode.Move)
        {
            if (Win32Interop.GetCursorPos(out var pt))
            {
                _controller.UpdateMoveDrag(new GridPoint(pt.X, pt.Y), mods);
            }
        }
        else if (_mode == GrabMode.Resize)
        {
            _controller.UpdateResizeDrag(currentFrame.Value, mods);
        }
    }

    private void HandleMoveSizeEnd(IntPtr hwnd)
    {
        if (_mode == GrabMode.None) return;

        var mods = Win32Interop.GetCurrentModifiers();
        var finalFrame = _activeHwnd != IntPtr.Zero ? _windowManager.GetVisualWindowFrame(_activeHwnd) : null;
        var mode = _mode;

        _pollTimer.Stop();
        _activeHwnd = IntPtr.Zero;
        _activeWindow = null;
        _mode = GrabMode.None;

        if (mode == GrabMode.Move || mode == GrabMode.Cancelled)
        {
            GridPoint? dropPt = Win32Interop.GetCursorPos(out var pt) ? new GridPoint(pt.X, pt.Y) : null;
            _controller.EndMoveDrag(mods, dropPt);
        }
        else if (mode == GrabMode.Resize)
        {
            if (_controller.EndResizeDrag(finalFrame, mods))
            {
                StateChanged?.Invoke();
            }
        }
        else
        {
            _controller.CancelDrag();
        }
    }

    private void ResetGrab()
    {
        _pollTimer.Stop();
        _activeHwnd = IntPtr.Zero;
        _activeWindow = null;
        _mode = GrabMode.None;
        _controller.CancelDrag();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pollTimer.Stop();
        if (_moveSizeHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_moveSizeHook);
            _moveSizeHook = IntPtr.Zero;
        }
        if (_locationHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_locationHook);
            _locationHook = IntPtr.Zero;
        }
        if (_destroyHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_destroyHook);
            _destroyHook = IntPtr.Zero;
        }
        if (_showHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_showHook);
            _showHook = IntPtr.Zero;
        }
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }
}
