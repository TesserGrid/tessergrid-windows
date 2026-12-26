using TesserGrid.Core.Geometry;

namespace TesserGrid.Core.Models;

/// <summary>Bounded per-window frame history supporting Undo Last Snap.</summary>
public sealed class WindowFrameHistory<TKey> where TKey : notnull
{
    private readonly int _maxDepthPerWindow;
    private readonly int _maxTrackedWindows;
    private readonly Dictionary<TKey, List<GridRect>> _stacks = new();
    private readonly List<TKey> _recencyOrder = [];

    public WindowFrameHistory(int maxDepthPerWindow = 20, int maxTrackedWindows = 200)
    {
        _maxDepthPerWindow = Math.Max(1, maxDepthPerWindow);
        _maxTrackedWindows = Math.Max(1, maxTrackedWindows);
    }

    public void Record(GridRect frame, TKey windowKey)
    {
        var std = frame.Standardized();
        if (!_stacks.TryGetValue(windowKey, out var stack))
        {
            stack = [];
            _stacks[windowKey] = stack;
        }

        if (stack.Count > 0 && GridRect.FramesAlign(stack[^1], std, 1.0))
        {
            Touch(windowKey);
            return;
        }

        stack.Add(std);
        if (stack.Count > _maxDepthPerWindow)
        {
            stack.RemoveRange(0, stack.Count - _maxDepthPerWindow);
        }

        Touch(windowKey);
        EvictIfNeeded();
    }

    public GridRect? PopLast(TKey windowKey)
    {
        if (!_stacks.TryGetValue(windowKey, out var stack) || stack.Count == 0)
        {
            return null;
        }
        var last = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        if (stack.Count == 0)
        {
            _stacks.Remove(windowKey);
            _recencyOrder.Remove(windowKey);
        }
        return last;
    }

    public void Clear(TKey windowKey)
    {
        _stacks.Remove(windowKey);
        _recencyOrder.Remove(windowKey);
    }

    public void ClearAll()
    {
        _stacks.Clear();
        _recencyOrder.Clear();
    }

    private void Touch(TKey windowKey)
    {
        _recencyOrder.Remove(windowKey);
        _recencyOrder.Add(windowKey);
    }

    private void EvictIfNeeded()
    {
        while (_recencyOrder.Count > _maxTrackedWindows)
        {
            var oldest = _recencyOrder[0];
            _recencyOrder.RemoveAt(0);
            _stacks.Remove(oldest);
        }
    }
}
