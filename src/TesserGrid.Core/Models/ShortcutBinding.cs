namespace TesserGrid.Core.Models;

public enum ShortcutAction
{
    MoveLeft,
    MoveRight,
    MoveUp,
    MoveDown,
    MoveToNextDisplay,
    MoveToPreviousDisplay,
    MoveToNextDesktop,
    MoveToPreviousDesktop,
    FocusLeft,
    FocusRight,
    FocusUp,
    FocusDown,
    SwapLeft,
    SwapRight,
    SwapUp,
    SwapDown,
    ExpandLeft,
    ExpandRight,
    ExpandUp,
    ExpandDown,
    ShrinkLeft,
    ShrinkRight,
    ShrinkUp,
    ShrinkDown,
    SnapLeftHalf,
    SnapRightHalf,
    SnapTopHalf,
    SnapBottomHalf,
    SnapTopLeftQuarter,
    SnapTopRightQuarter,
    SnapBottomLeftQuarter,
    SnapBottomRightQuarter,
    CenterWindow,
    QuickSnapOverlay,
    TileAllWindows,
    TileDwindle,
    SnapFullGrid,
    UndoLastSnap,
    ToggleGridEditor,
    CycleNextLayout,
    CyclePreviousLayout,
    ToggleLockGridLayout,
    TogglePause,
}

public enum ShortcutCategory
{
    Move,
    Focus,
    Expand,
    Shrink,
    QuickSnap,
    Workspace,
}

public sealed record ShortcutActionMetadata(
    ShortcutAction Action,
    string JsonKey,
    string Title,
    ShortcutCategory Category);

public readonly record struct ShortcutModifiers(
    bool Control = false,
    bool Alt = false,
    bool Shift = false,
    bool Win = false)
{
    public bool HasAny => Control || Alt || Shift || Win;

    /// <summary>Win32 RegisterHotKey MOD_* bitmask (MOD_ALT=0x0001, MOD_CONTROL=0x0002, MOD_SHIFT=0x0004, MOD_WIN=0x0008).</summary>
    public uint ToWin32Modifiers()
    {
        uint flags = 0;
        if (Alt) flags |= 0x0001;
        if (Control) flags |= 0x0002;
        if (Shift) flags |= 0x0004;
        if (Win) flags |= 0x0008;
        return flags;
    }
}

public sealed record ShortcutBinding(string Key, ShortcutModifiers Modifiers)
{
    public static bool BindingsEqual(ShortcutBinding? a, ShortcutBinding? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return string.Equals(a.CanonicalKey(), b.CanonicalKey(), StringComparison.Ordinal);
    }

    public string FormatDisplay()
    {
        var parts = new List<string>();
        if (Modifiers.Control) parts.Add("Ctrl");
        if (Modifiers.Alt) parts.Add("Alt");
        if (Modifiers.Shift) parts.Add("Shift");
        if (Modifiers.Win) parts.Add("Win");
        parts.Add(DisplayKeyLabel(Key));
        return string.Join("+", parts);
    }

    public string CanonicalKey()
    {
        var parts = new List<string>();
        if (Modifiers.Control) parts.Add("ctrl");
        if (Modifiers.Alt) parts.Add("alt");
        if (Modifiers.Shift) parts.Add("shift");
        if (Modifiers.Win) parts.Add("win");
        parts.Add(Key.Trim().ToLowerInvariant());
        return string.Join("+", parts);
    }

    /// <summary>Maps normalized portable key names to Win32 Virtual-Key (VK_*) codes.</summary>
    public uint ToWin32VirtualKey()
    {
        var k = Key.Trim();
        if (k.Length == 1)
        {
            var upper = char.ToUpperInvariant(k[0]);
            if (upper is >= 'A' and <= 'Z') return upper;
            if (upper is >= '0' and <= '9') return upper;
            return upper switch
            {
                ']' => 0xDD, // VK_OEM_6
                '[' => 0xDB, // VK_OEM_4
                ';' => 0xBA,
                '=' => 0xBB,
                ',' => 0xBC,
                '-' => 0xBD,
                '.' => 0xBE,
                '/' => 0xBF,
                '`' => 0xC0,
                '\\' => 0xDC,
                '\'' => 0xDE,
                _ => 0,
            };
        }

        return k.ToLowerInvariant() switch
        {
            "left" => 0x25,       // VK_LEFT
            "up" => 0x26,         // VK_UP
            "right" => 0x27,      // VK_RIGHT
            "down" => 0x28,       // VK_DOWN
            "return" or "enter" => 0x0D, // VK_RETURN
            "space" => 0x20,      // VK_SPACE
            "tab" => 0x09,        // VK_TAB
            "escape" or "esc" => 0x1B,
            "backspace" => 0x08,
            "insert" or "ins" => 0x2D,
            "delete" or "del" => 0x2E,
            "page_up" or "pageup" or "pgup" => 0x21,
            "page_down" or "pagedown" or "pgdn" => 0x22,
            "home" => 0x24,
            "end" => 0x23,
            "bracketright" => 0xDD,
            "bracketleft" => 0xDB,
            "f1" => 0x70,
            "f2" => 0x71,
            "f3" => 0x72,
            "f4" => 0x73,
            "f5" => 0x74,
            "f6" => 0x75,
            "f7" => 0x76,
            "f8" => 0x77,
            "f9" => 0x78,
            "f10" => 0x79,
            "f11" => 0x7A,
            "f12" => 0x7B,
            "f13" => 0x7C,
            "f14" => 0x7D,
            "f15" => 0x7E,
            "f16" => 0x7F,
            "f17" => 0x80,
            "f18" => 0x81,
            "f19" => 0x82,
            "f20" => 0x83,
            "numpad0" or "kp_0" => 0x60,
            "numpad1" or "kp_1" => 0x61,
            "numpad2" or "kp_2" => 0x62,
            "numpad3" or "kp_3" => 0x63,
            "numpad4" or "kp_4" => 0x64,
            "numpad5" or "kp_5" => 0x65,
            "numpad6" or "kp_6" => 0x66,
            "numpad7" or "kp_7" => 0x67,
            "numpad8" or "kp_8" => 0x68,
            "numpad9" or "kp_9" => 0x69,
            "multiply" or "kp_multiply" => 0x6A,
            "add" or "kp_add" => 0x6B,
            "subtract" or "kp_subtract" => 0x6D,
            "decimal" or "kp_decimal" => 0x6E,
            "divide" or "kp_divide" => 0x6F,
            _ => 0,
        };
    }

    public static string? KeyNameFromWin32VirtualKey(uint vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString().ToLowerInvariant(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x60 and <= 0x69 => $"NumPad{vk - 0x60}",
        0x6A => "Multiply",
        0x6B => "Add",
        0x6D => "Subtract",
        0x6E => "Decimal",
        0x6F => "Divide",
        0x09 => "Tab",
        0x08 => "BackSpace",
        0x2D => "Insert",
        0x2E => "Delete",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x0D => "Return",
        0x20 => "space",
        0x21 => "Page_Up",
        0x22 => "Page_Down",
        0x23 => "End",
        0x24 => "Home",
        0xDD => "bracketright",
        0xDB => "bracketleft",
        >= 0x70 and <= 0x83 => $"F{vk - 0x6F}",
        _ => null,
    };

    public static string DisplayKeyLabel(string key) => key.Trim().ToLowerInvariant() switch
    {
        "left" => "←",
        "right" => "→",
        "up" => "↑",
        "down" => "↓",
        "return" or "enter" => "Enter",
        "bracketright" or "]" => "]",
        "bracketleft" or "[" => "[",
        "space" => "Space",
        "tab" => "Tab",
        "page_up" or "pageup" => "PgUp",
        "page_down" or "pagedown" => "PgDn",
        "home" => "Home",
        "end" => "End",
        "insert" or "ins" => "Ins",
        "delete" or "del" => "Del",
        "escape" => "Esc",
        "backspace" => "Backspace",
        "numpad0" or "kp_0" => "Num 0",
        "numpad1" or "kp_1" => "Num 1",
        "numpad2" or "kp_2" => "Num 2",
        "numpad3" or "kp_3" => "Num 3",
        "numpad4" or "kp_4" => "Num 4",
        "numpad5" or "kp_5" => "Num 5",
        "numpad6" or "kp_6" => "Num 6",
        "numpad7" or "kp_7" => "Num 7",
        "numpad8" or "kp_8" => "Num 8",
        "numpad9" or "kp_9" => "Num 9",
        "multiply" or "kp_multiply" => "Num *",
        "add" or "kp_add" => "Num +",
        "subtract" or "kp_subtract" => "Num -",
        "decimal" or "kp_decimal" => "Num .",
        "divide" or "kp_divide" => "Num /",
        var s when s.Length == 1 => s.ToUpperInvariant(),
        _ => key,
    };
}

public sealed record NamedShortcutEntry(string Id, string Label, ShortcutBinding Binding);

public static class ShortcutCatalog
{
    public static readonly IReadOnlyList<ShortcutAction> AllActions =
    [
        ShortcutAction.MoveLeft,
        ShortcutAction.MoveRight,
        ShortcutAction.MoveUp,
        ShortcutAction.MoveDown,
        ShortcutAction.MoveToNextDisplay,
        ShortcutAction.MoveToPreviousDisplay,
        ShortcutAction.MoveToNextDesktop,
        ShortcutAction.MoveToPreviousDesktop,
        ShortcutAction.FocusLeft,
        ShortcutAction.FocusRight,
        ShortcutAction.FocusUp,
        ShortcutAction.FocusDown,
        ShortcutAction.SwapLeft,
        ShortcutAction.SwapRight,
        ShortcutAction.SwapUp,
        ShortcutAction.SwapDown,
        ShortcutAction.ExpandLeft,
        ShortcutAction.ExpandRight,
        ShortcutAction.ExpandUp,
        ShortcutAction.ExpandDown,
        ShortcutAction.ShrinkLeft,
        ShortcutAction.ShrinkRight,
        ShortcutAction.ShrinkUp,
        ShortcutAction.ShrinkDown,
        ShortcutAction.SnapLeftHalf,
        ShortcutAction.SnapRightHalf,
        ShortcutAction.SnapTopHalf,
        ShortcutAction.SnapBottomHalf,
        ShortcutAction.SnapTopLeftQuarter,
        ShortcutAction.SnapTopRightQuarter,
        ShortcutAction.SnapBottomLeftQuarter,
        ShortcutAction.SnapBottomRightQuarter,
        ShortcutAction.CenterWindow,
        ShortcutAction.QuickSnapOverlay,
        ShortcutAction.TileAllWindows,
        ShortcutAction.TileDwindle,
        ShortcutAction.SnapFullGrid,
        ShortcutAction.UndoLastSnap,
        ShortcutAction.ToggleGridEditor,
        ShortcutAction.CycleNextLayout,
        ShortcutAction.CyclePreviousLayout,
        ShortcutAction.ToggleLockGridLayout,
        ShortcutAction.TogglePause,
    ];

    public static readonly IReadOnlyList<ShortcutCategory> AllCategories =
    [
        ShortcutCategory.Move,
        ShortcutCategory.Focus,
        ShortcutCategory.Expand,
        ShortcutCategory.Shrink,
        ShortcutCategory.QuickSnap,
        ShortcutCategory.Workspace,
    ];

    public static readonly IReadOnlyDictionary<ShortcutCategory, string> CategoryLabels =
        new Dictionary<ShortcutCategory, string>
        {
            [ShortcutCategory.Move] = "Move Window",
            [ShortcutCategory.Focus] = "Focus Window",
            [ShortcutCategory.Expand] = "Expand Span",
            [ShortcutCategory.Shrink] = "Shrink Span",
            [ShortcutCategory.QuickSnap] = "Quick Snap",
            [ShortcutCategory.Workspace] = "Workspace & Editor",
        };

    public static readonly IReadOnlyDictionary<ShortcutAction, ShortcutActionMetadata> Metadata =
        new Dictionary<ShortcutAction, ShortcutActionMetadata>
        {
            [ShortcutAction.MoveLeft] = new(ShortcutAction.MoveLeft, "moveLeft", "Move Window Left", ShortcutCategory.Move),
            [ShortcutAction.MoveRight] = new(ShortcutAction.MoveRight, "moveRight", "Move Window Right", ShortcutCategory.Move),
            [ShortcutAction.MoveUp] = new(ShortcutAction.MoveUp, "moveUp", "Move Window Up", ShortcutCategory.Move),
            [ShortcutAction.MoveDown] = new(ShortcutAction.MoveDown, "moveDown", "Move Window Down", ShortcutCategory.Move),
            [ShortcutAction.MoveToNextDisplay] = new(ShortcutAction.MoveToNextDisplay, "moveToNextDisplay", "Move Window to Next Display", ShortcutCategory.Move),
            [ShortcutAction.MoveToPreviousDisplay] = new(ShortcutAction.MoveToPreviousDisplay, "moveToPreviousDisplay", "Move Window to Previous Display", ShortcutCategory.Move),
            [ShortcutAction.MoveToNextDesktop] = new(ShortcutAction.MoveToNextDesktop, "moveToNextDesktop", "Move Window to Next Desktop", ShortcutCategory.Move),
            [ShortcutAction.MoveToPreviousDesktop] = new(ShortcutAction.MoveToPreviousDesktop, "moveToPreviousDesktop", "Move Window to Previous Desktop", ShortcutCategory.Move),
            [ShortcutAction.FocusLeft] = new(ShortcutAction.FocusLeft, "focusLeft", "Focus Window Left", ShortcutCategory.Focus),
            [ShortcutAction.FocusRight] = new(ShortcutAction.FocusRight, "focusRight", "Focus Window Right", ShortcutCategory.Focus),
            [ShortcutAction.FocusUp] = new(ShortcutAction.FocusUp, "focusUp", "Focus Window Up", ShortcutCategory.Focus),
            [ShortcutAction.FocusDown] = new(ShortcutAction.FocusDown, "focusDown", "Focus Window Down", ShortcutCategory.Focus),
            [ShortcutAction.SwapLeft] = new(ShortcutAction.SwapLeft, "swapLeft", "Swap Window Left", ShortcutCategory.Move),
            [ShortcutAction.SwapRight] = new(ShortcutAction.SwapRight, "swapRight", "Swap Window Right", ShortcutCategory.Move),
            [ShortcutAction.SwapUp] = new(ShortcutAction.SwapUp, "swapUp", "Swap Window Up", ShortcutCategory.Move),
            [ShortcutAction.SwapDown] = new(ShortcutAction.SwapDown, "swapDown", "Swap Window Down", ShortcutCategory.Move),

            [ShortcutAction.ExpandLeft] = new(ShortcutAction.ExpandLeft, "expandLeft", "Expand Span Left", ShortcutCategory.Expand),
            [ShortcutAction.ExpandRight] = new(ShortcutAction.ExpandRight, "expandRight", "Expand Span Right", ShortcutCategory.Expand),
            [ShortcutAction.ExpandUp] = new(ShortcutAction.ExpandUp, "expandUp", "Expand Span Up", ShortcutCategory.Expand),
            [ShortcutAction.ExpandDown] = new(ShortcutAction.ExpandDown, "expandDown", "Expand Span Down", ShortcutCategory.Expand),

            [ShortcutAction.ShrinkLeft] = new(ShortcutAction.ShrinkLeft, "shrinkLeft", "Shrink Span from Right", ShortcutCategory.Shrink),
            [ShortcutAction.ShrinkRight] = new(ShortcutAction.ShrinkRight, "shrinkRight", "Shrink Span from Left", ShortcutCategory.Shrink),
            [ShortcutAction.ShrinkUp] = new(ShortcutAction.ShrinkUp, "shrinkUp", "Shrink Span from Bottom", ShortcutCategory.Shrink),
            [ShortcutAction.ShrinkDown] = new(ShortcutAction.ShrinkDown, "shrinkDown", "Shrink Span from Top", ShortcutCategory.Shrink),

            [ShortcutAction.SnapLeftHalf] = new(ShortcutAction.SnapLeftHalf, "snapLeftHalf", "Snap to Left Half", ShortcutCategory.QuickSnap),
            [ShortcutAction.SnapRightHalf] = new(ShortcutAction.SnapRightHalf, "snapRightHalf", "Snap to Right Half", ShortcutCategory.QuickSnap),
            [ShortcutAction.SnapTopHalf] = new(ShortcutAction.SnapTopHalf, "snapTopHalf", "Snap to Top Half", ShortcutCategory.QuickSnap),
            [ShortcutAction.SnapBottomHalf] = new(ShortcutAction.SnapBottomHalf, "snapBottomHalf", "Snap to Bottom Half", ShortcutCategory.QuickSnap),
            [ShortcutAction.SnapTopLeftQuarter] = new(ShortcutAction.SnapTopLeftQuarter, "snapTopLeftQuarter", "Snap to Top-Left Quarter", ShortcutCategory.QuickSnap),
            [ShortcutAction.SnapTopRightQuarter] = new(ShortcutAction.SnapTopRightQuarter, "snapTopRightQuarter", "Snap to Top-Right Quarter", ShortcutCategory.QuickSnap),
            [ShortcutAction.SnapBottomLeftQuarter] = new(ShortcutAction.SnapBottomLeftQuarter, "snapBottomLeftQuarter", "Snap to Bottom-Left Quarter", ShortcutCategory.QuickSnap),
            [ShortcutAction.SnapBottomRightQuarter] = new(ShortcutAction.SnapBottomRightQuarter, "snapBottomRightQuarter", "Snap to Bottom-Right Quarter", ShortcutCategory.QuickSnap),
            [ShortcutAction.CenterWindow] = new(ShortcutAction.CenterWindow, "centerWindow", "Center Window", ShortcutCategory.QuickSnap),
            [ShortcutAction.QuickSnapOverlay] = new(ShortcutAction.QuickSnapOverlay, "quickSnapOverlay", "Quick Snap Overlay", ShortcutCategory.QuickSnap),
            [ShortcutAction.TileAllWindows] = new(ShortcutAction.TileAllWindows, "tileAllWindows", "Tile All Open Windows", ShortcutCategory.QuickSnap),
            [ShortcutAction.TileDwindle] = new(ShortcutAction.TileDwindle, "tileDwindle", "Tile Windows with Dwindle", ShortcutCategory.QuickSnap),

            [ShortcutAction.SnapFullGrid] = new(ShortcutAction.SnapFullGrid, "snapFullGrid", "Snap to Full Grid", ShortcutCategory.Workspace),
            [ShortcutAction.UndoLastSnap] = new(ShortcutAction.UndoLastSnap, "undoLastSnap", "Undo Last Snap", ShortcutCategory.Workspace),
            [ShortcutAction.ToggleGridEditor] = new(ShortcutAction.ToggleGridEditor, "toggleGridEditor", "Open Grid Layout Editor", ShortcutCategory.Workspace),
            [ShortcutAction.CycleNextLayout] = new(ShortcutAction.CycleNextLayout, "cycleNextLayout", "Cycle Next Grid Layout", ShortcutCategory.Workspace),
            [ShortcutAction.CyclePreviousLayout] = new(ShortcutAction.CyclePreviousLayout, "cyclePreviousLayout", "Cycle Previous Grid Layout", ShortcutCategory.Workspace),
            [ShortcutAction.ToggleLockGridLayout] = new(ShortcutAction.ToggleLockGridLayout, "toggleLockGridLayout", "Toggle Lock Grid Layout", ShortcutCategory.Workspace),
            [ShortcutAction.TogglePause] = new(ShortcutAction.TogglePause, "togglePause", "Pause / Resume TesserGrid", ShortcutCategory.Workspace),
        };

    public static bool TryParseJsonKey(string key, out ShortcutAction action)
    {
        foreach (var entry in Metadata.Values)
        {
            if (string.Equals(entry.JsonKey, key, StringComparison.OrdinalIgnoreCase))
            {
                action = entry.Action;
                return true;
            }
        }
        action = default;
        return false;
    }

    /// <summary>
    /// Non-conflicting default Windows shortcuts (avoids Win+Arrows Aero Snap and Win+Ctrl+Arrows Virtual Desktops).
    /// Optional halves/quarters, swap, adjacent-desktop, auto-tile, and pause actions remain unbound by default.
    /// </summary>
    public static Dictionary<ShortcutAction, ShortcutBinding> DefaultWindowsShortcuts() => new()
    {
        [ShortcutAction.MoveLeft] = new("Left", new(Control: true, Alt: true)),
        [ShortcutAction.MoveRight] = new("Right", new(Control: true, Alt: true)),
        [ShortcutAction.MoveUp] = new("Up", new(Control: true, Alt: true)),
        [ShortcutAction.MoveDown] = new("Down", new(Control: true, Alt: true)),
        [ShortcutAction.MoveToNextDisplay] = new("Right", new(Control: true, Alt: true, Win: true)),
        [ShortcutAction.MoveToPreviousDisplay] = new("Left", new(Control: true, Alt: true, Win: true)),

        [ShortcutAction.ExpandLeft] = new("Left", new(Control: true, Alt: true, Shift: true)),
        [ShortcutAction.ExpandRight] = new("Right", new(Control: true, Alt: true, Shift: true)),
        [ShortcutAction.ExpandUp] = new("Up", new(Control: true, Alt: true, Shift: true)),
        [ShortcutAction.ExpandDown] = new("Down", new(Control: true, Alt: true, Shift: true)),

        [ShortcutAction.ShrinkLeft] = new("Left", new(Control: true, Shift: true, Win: true)),
        [ShortcutAction.ShrinkRight] = new("Right", new(Control: true, Shift: true, Win: true)),
        [ShortcutAction.ShrinkUp] = new("Up", new(Control: true, Shift: true, Win: true)),
        [ShortcutAction.ShrinkDown] = new("Down", new(Control: true, Shift: true, Win: true)),

        [ShortcutAction.CenterWindow] = new("c", new(Control: true, Alt: true)),
        [ShortcutAction.QuickSnapOverlay] = new("space", new(Control: true, Alt: true)),
        [ShortcutAction.SnapFullGrid] = new("Return", new(Control: true, Alt: true)),
        [ShortcutAction.UndoLastSnap] = new("z", new(Control: true, Alt: true)),
        [ShortcutAction.ToggleGridEditor] = new("g", new(Control: true, Alt: true)),
        [ShortcutAction.CycleNextLayout] = new("bracketright", new(Control: true, Alt: true)),
        [ShortcutAction.CyclePreviousLayout] = new("bracketleft", new(Control: true, Alt: true)),
        [ShortcutAction.ToggleLockGridLayout] = new("l", new(Control: true, Alt: true)),
    };

    public static Dictionary<ShortcutAction, List<string>> FindConflicts(
        IReadOnlyDictionary<ShortcutAction, ShortcutBinding> bindings,
        IReadOnlySet<ShortcutAction>? failedRegistrations = null)
    {
        var bySig = new Dictionary<string, List<ShortcutAction>>(StringComparer.Ordinal);
        foreach (var action in AllActions)
        {
            if (!bindings.TryGetValue(action, out var binding)) continue;
            var sig = binding.CanonicalKey();
            if (!bySig.TryGetValue(sig, out var list))
            {
                list = [];
                bySig[sig] = list;
            }
            list.Add(action);
        }

        var conflicts = new Dictionary<ShortcutAction, List<string>>();
        foreach (var action in AllActions)
        {
            var reasons = new List<string>();
            if (bindings.TryGetValue(action, out var binding))
            {
                var sig = binding.CanonicalKey();
                if (bySig.TryGetValue(sig, out var peers))
                {
                    foreach (var peer in peers)
                    {
                        if (peer != action)
                        {
                            reasons.Add($"Duplicates \"{Metadata[peer].Title}\"");
                        }
                    }
                }
            }
            if (failedRegistrations is not null && failedRegistrations.Contains(action))
            {
                reasons.Add("Could not register hotkey (in use by Windows or another app)");
            }
            if (reasons.Count > 0)
            {
                conflicts[action] = reasons;
            }
        }
        return conflicts;
    }

    public static Dictionary<string, List<string>> FindAllConflicts(
        IReadOnlyList<NamedShortcutEntry> entries,
        IReadOnlySet<string>? failedIds = null)
    {
        var bySig = new Dictionary<string, List<NamedShortcutEntry>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var sig = entry.Binding.CanonicalKey();
            if (!bySig.TryGetValue(sig, out var list))
            {
                list = [];
                bySig[sig] = list;
            }
            list.Add(entry);
        }

        var conflicts = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var reasons = new List<string>();
            var sig = entry.Binding.CanonicalKey();
            if (bySig.TryGetValue(sig, out var peers))
            {
                foreach (var peer in peers)
                {
                    if (!string.Equals(peer.Id, entry.Id, StringComparison.Ordinal))
                    {
                        reasons.Add($"Duplicates \"{peer.Label}\"");
                    }
                }
            }
            if (failedIds is not null && failedIds.Contains(entry.Id))
            {
                reasons.Add("Could not register hotkey (in use by Windows or another app)");
            }
            if (reasons.Count > 0)
            {
                conflicts[entry.Id] = reasons;
            }
        }
        return conflicts;
    }
}
