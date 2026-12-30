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
    private readonly DispatcherTimer _automaticTilingTimer;

    // Keep delegates rooted so GC never collects them while hooked
    private readonly Win32Interop.WinEventDelegate _moveSizeCallback;
    private readonly Win32Interop.WinEventDelegate _destroyCallback;
    private readonly Win32Interop.WinEventDelegate _showCallback;
    private readonly Win32Interop.WinEventDelegate _lifecycleCallback;

    private IntPtr _moveSizeHook;
    private IntPtr _locationHook;
    private IntPtr _destroyHook;
    private IntPtr _showHook;
    private IntPtr _createHook;
    private IntPtr _hideHook;
    private IntPtr _minimizeHook;
    private IntPtr _foregroundHook;
    private bool _automaticHooksInstalled;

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

        _automaticTilingTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(300),
        };
        _automaticTilingTimer.Tick += OnAutomaticTilingTick;

        _moveSizeCallback = OnWinEvent;
        _destroyCallback = OnDestroyEvent;
        _showCallback = OnWindowShownEvent;
        _lifecycleCallback = OnAutomaticLifecycleEvent;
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
        SyncAutomaticTilingHooks();
    }

    public void SyncAutomaticTilingHooks()
    {
        if (_disposed) return;
        if (!_dispatcher.CheckAccess())
        {
            if (!_dispatcher.HasShutdownStarted)
            {
                _dispatcher.BeginInvoke(SyncAutomaticTilingHooks);
            }
            return;
        }

        var shouldObserve = _controller.AutomaticTiling && !_controller.IsPaused;
        if (!shouldObserve)
        {
            _automaticTilingTimer.Stop();
            UnhookAutomaticTilingEvents();
            return;
        }

        if (_automaticHooksInstalled) return;
        _automaticHooksInstalled = true;

        var flags = Win32Interop.WINEVENT_OUTOFCONTEXT | Win32Interop.WINEVENT_SKIPOWNPROCESS;
        _createHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_OBJECT_CREATE,
            Win32Interop.EVENT_OBJECT_CREATE,
            IntPtr.Zero,
            _lifecycleCallback,
            0,
            0,
            flags);

        _hideHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_OBJECT_HIDE,
            Win32Interop.EVENT_OBJECT_HIDE,
            IntPtr.Zero,
            _lifecycleCallback,
            0,
            0,
            flags);

        _minimizeHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_SYSTEM_MINIMIZESTART,
            Win32Interop.EVENT_SYSTEM_MINIMIZEEND,
            IntPtr.Zero,
            _lifecycleCallback,
            0,
            0,
            flags);

        _foregroundHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_SYSTEM_FOREGROUND,
            Win32Interop.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _lifecycleCallback,
            0,
            0,
            flags);
    }

    private void UnhookAutomaticTilingEvents()
    {
        _automaticHooksInstalled = false;
        if (_createHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_createHook);
            _createHook = IntPtr.Zero;
        }
        if (_hideHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_hideHook);
            _hideHook = IntPtr.Zero;
        }
        if (_minimizeHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_minimizeHook);
            _minimizeHook = IntPtr.Zero;
        }
        if (_foregroundHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }
    }

    private void ScheduleAutomaticTiling()
    {
        if (_disposed || !_controller.AutomaticTiling || _controller.IsPaused || _controller.IsGridEditorOpen)
        {
            return;
        }
        _automaticTilingTimer.Stop();
        _automaticTilingTimer.Start();
    }

    private void OnAutomaticTilingTick(object? sender, EventArgs e)
    {
        _automaticTilingTimer.Stop();
        if (_disposed || !_controller.AutomaticTiling || _controller.IsPaused || _controller.IsGridEditorOpen)
        {
            return;
        }
        if (Win32Interop.IsAnyMouseButtonDown() ||
            _controller.IsQuickSnapOverlayOpen ||
            _controller.IsMoveDragActive ||
            _controller.IsResizeDragActive)
        {
            ScheduleAutomaticTiling();
            return;
        }
        _controller.UpdateAutomaticTilingMembership();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed || _dispatcher.HasShutdownStarted) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed)
            {
                _automaticTilingTimer.Stop();
                _controller.RealignAllDisplays();
            }
        });
    }

    private void OnAutomaticLifecycleEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero || idObject != Win32Interop.OBJID_WINDOW || idChild != Win32Interop.CHILDID_SELF)
        {
            return;
        }
        if (!_controller.AutomaticTiling || _controller.IsPaused) return;

        var windowId = WindowManager.FormatWindowId(hwnd);
        switch (eventType)
        {
            case Win32Interop.EVENT_OBJECT_CREATE:
            case Win32Interop.EVENT_SYSTEM_MINIMIZEEND:
                if (!_windowManager.IsTopLevelStandardCandidateForEvent(hwnd)) return;
                _dispatcher.BeginInvoke(ScheduleAutomaticTiling);
                break;

            case Win32Interop.EVENT_OBJECT_HIDE:
                if (!_controller.IsInAutomaticMembership(windowId)) return;
                _dispatcher.BeginInvoke(ScheduleAutomaticTiling);
                break;

            case Win32Interop.EVENT_SYSTEM_MINIMIZESTART:
                if (!_controller.IsInAutomaticMembership(windowId) &&
                    !_windowManager.IsTopLevelStandardCandidateForEvent(hwnd))
                {
                    return;
                }
                _dispatcher.BeginInvoke(ScheduleAutomaticTiling);
                break;

            case Win32Interop.EVENT_SYSTEM_FOREGROUND:
                if (!_windowManager.IsTopLevelStandardCandidateForEvent(hwnd)) return;
                if (_controller.IsInAutomaticMembership(windowId)) return;
                _dispatcher.BeginInvoke(ScheduleAutomaticTiling);
                break;
        }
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
        if (_disposed || hwnd == IntPtr.Zero || idObject != Win32Interop.OBJID_WINDOW || idChild != Win32Interop.CHILDID_SELF) return;
        if (_controller.IsPaused) return;

        var hasRules = _controller.WindowRules.Count > 0;
        var autoTile = _controller.AutomaticTiling;
        if (!hasRules && !autoTile) return;

        if (autoTile && _windowManager.IsTopLevelStandardCandidateForEvent(hwnd))
        {
            _dispatcher.BeginInvoke(ScheduleAutomaticTiling);
        }

        if (!hasRules) return;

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
        if (_disposed || hwnd == IntPtr.Zero || idObject != Win32Interop.OBJID_WINDOW || idChild != Win32Interop.CHILDID_SELF) return;
        var windowId = WindowManager.FormatWindowId(hwnd);
        var wasInAutoMembership = _controller.AutomaticTiling &&
                                  !_controller.IsPaused &&
                                  _controller.IsInAutomaticMembership(windowId);
        _dispatcher.BeginInvoke(() =>
        {
            if (hwnd == _activeHwnd)
            {
                ResetGrab();
            }
            _controller.OnWindowClosed(windowId);
            if (wasInAutoMembership)
            {
                ScheduleAutomaticTiling();
            }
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
            if (_controller.AutomaticTiling && !_controller.IsPaused)
            {
                // Preserve arrangement after manual drags (including cross-display moves)
                // until the next window opens, closes, minimizes, or returns.
                _controller.ResetAutomaticTilingMembership();
            }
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
        _automaticTilingTimer.Stop();
        UnhookAutomaticTilingEvents();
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
