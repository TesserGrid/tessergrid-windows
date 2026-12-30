namespace TesserGrid.Core.Models;

/// <summary>Modifier key required while dragging a window to activate the snap overlay.</summary>
public enum DragTriggerModifier
{
    Shift,
    Win,
    Alt,
    Control,
    None,
}

/// <summary>Secondary modifier key held while dragging to sweep across multiple grid tiles.</summary>
public enum SweepModifier
{
    Automatic,
    Alt,
    Shift,
    Control,
    Win,
}

public static class ModifierLabels
{
    public static readonly IReadOnlyList<DragTriggerModifier> AllDragTriggers =
    [
        DragTriggerModifier.Shift,
        DragTriggerModifier.Win,
        DragTriggerModifier.Alt,
        DragTriggerModifier.Control,
        DragTriggerModifier.None,
    ];

    public static readonly IReadOnlyList<SweepModifier> AllSweepModifiers =
    [
        SweepModifier.Automatic,
        SweepModifier.Alt,
        SweepModifier.Shift,
        SweepModifier.Control,
        SweepModifier.Win,
    ];

    public static string DisplayName(this DragTriggerModifier trigger) => trigger switch
    {
        DragTriggerModifier.Shift => "Shift",
        DragTriggerModifier.Win => "Win (Windows Key)",
        DragTriggerModifier.Alt => "Alt",
        DragTriggerModifier.Control => "Control (Ctrl)",
        DragTriggerModifier.None => "None (Always on Drag)",
        _ => "Shift",
    };

    public static string DisplayName(this SweepModifier modifier) => modifier switch
    {
        SweepModifier.Automatic => "Automatic (Alt / Shift)",
        SweepModifier.Alt => "Alt",
        SweepModifier.Shift => "Shift",
        SweepModifier.Control => "Control (Ctrl)",
        SweepModifier.Win => "Win",
        _ => "Automatic (Alt / Shift)",
    };

    public static string ToJsonString(this DragTriggerModifier trigger) => trigger switch
    {
        DragTriggerModifier.Shift => "shift",
        DragTriggerModifier.Win => "win",
        DragTriggerModifier.Alt => "alt",
        DragTriggerModifier.Control => "control",
        DragTriggerModifier.None => "none",
        _ => "shift",
    };

    public static string ToJsonString(this SweepModifier modifier) => modifier switch
    {
        SweepModifier.Automatic => "automatic",
        SweepModifier.Alt => "alt",
        SweepModifier.Shift => "shift",
        SweepModifier.Control => "control",
        SweepModifier.Win => "win",
        _ => "automatic",
    };

    public static DragTriggerModifier ParseDragTrigger(string? raw) => (raw ?? "").Trim().ToLowerInvariant() switch
    {
        "shift" => DragTriggerModifier.Shift,
        "win" or "windows" or "super" or "meta" or "command" => DragTriggerModifier.Win,
        "alt" or "option" => DragTriggerModifier.Alt,
        "control" or "ctrl" => DragTriggerModifier.Control,
        "none" => DragTriggerModifier.None,
        _ => DragTriggerModifier.Shift,
    };

    public static SweepModifier ParseSweepModifier(string? raw) => (raw ?? "").Trim().ToLowerInvariant() switch
    {
        "automatic" => SweepModifier.Automatic,
        "alt" or "option" => SweepModifier.Alt,
        "shift" => SweepModifier.Shift,
        "control" or "ctrl" => SweepModifier.Control,
        "win" or "windows" or "super" or "meta" or "command" => SweepModifier.Win,
        _ => SweepModifier.Automatic,
    };

    public static (DragTriggerModifier Modifier, string Label) ResolveSecondarySweepModifier(
        DragTriggerModifier dragTrigger,
        SweepModifier preferred = SweepModifier.Automatic)
    {
        var preferredAsTrigger = preferred switch
        {
            SweepModifier.Alt => DragTriggerModifier.Alt,
            SweepModifier.Shift => DragTriggerModifier.Shift,
            SweepModifier.Control => DragTriggerModifier.Control,
            SweepModifier.Win => DragTriggerModifier.Win,
            _ => DragTriggerModifier.None,
        };

        DragTriggerModifier chosen;
        if (preferred != SweepModifier.Automatic && preferredAsTrigger != dragTrigger)
        {
            chosen = preferredAsTrigger;
        }
        else
        {
            chosen = dragTrigger == DragTriggerModifier.Alt
                ? DragTriggerModifier.Shift
                : DragTriggerModifier.Alt;
        }

        var label = chosen switch
        {
            DragTriggerModifier.Win => "Win",
            DragTriggerModifier.Alt => "Alt",
            DragTriggerModifier.Shift => "Shift",
            DragTriggerModifier.Control => "Ctrl",
            _ => "Alt",
        };
        return (chosen, label);
    }
}

public sealed record AppSettings
{
    /// <summary>Master pause switch suspending drag-to-snap, linked resizing, rules, and hotkeys (except TogglePause).</summary>
    public bool IsPaused { get; init; } = false;
    public bool EnableDragToSnap { get; init; } = true;
    /// <summary>Default on Windows is Shift (matching FancyZones ergonomics without triggering the Start menu).</summary>
    public DragTriggerModifier DragTrigger { get; init; } = DragTriggerModifier.Shift;
    public SweepModifier SweepModifier { get; init; } = SweepModifier.Automatic;
    public double DividerSpanThreshold { get; init; } = 24;
    public bool EnableDividerAutoSpan { get; init; } = true;
    public bool EnableLinkedWindowResizing { get; init; } = true;
    public bool LockGridLayout { get; init; } = false;
    /// <summary>When <c>true</c>, restores a snapped window's pre-snap size when dragged away normally (unsnap).</summary>
    public bool RestoreSizeOnUnsnap { get; init; } = true;
    /// <summary>When <c>true</c>, dragging a window to the top edge opens the grid overlay and left/right edges snap to halves.</summary>
    public bool EnableEdgeSnapping { get; init; } = false;
    /// <summary>Optional activation delay in milliseconds (0..500) before showing the overlay when DragTrigger == None.</summary>
    public int DragActivationDelayMs { get; init; } = 0;
    /// <summary>Whether to show snap flash &amp; toast HUDs for keyboard actions.</summary>
    public bool ShowVisualFeedback { get; init; } = true;
    /// <summary>Opacity multiplier (0.4..1.0) applied to the drag-to-snap and Quick Snap overlays.</summary>
    public double OverlayOpacity { get; init; } = 1.0;
    /// <summary>Whether to automatically realign snapped windows when display resolution, DPI, or taskbar bounds change.</summary>
    public bool AutoRealignOnDisplayChange { get; init; } = true;
    /// <summary>Whether to automatically tile standard windows on each affected display when windows open, close, minimize, or return.</summary>
    public bool AutomaticTiling { get; init; } = false;
    /// <summary>Opt-in automatic update checks against GitHub Releases (at most once every 24 hours; off by default).</summary>
    public bool CheckForUpdatesAutomatically { get; init; } = false;
    /// <summary>When <c>true</c>, switches to the destination Desktop after moving a window to another Virtual Desktop.</summary>
    public bool FollowWindowToDesktop { get; init; } = true;
    /// <summary>When <c>true</c>, re-snaps a window moved to another Desktop onto that Desktop's active grid layout.</summary>
    public bool RealignWindowOnDesktopMove { get; init; } = true;
    /// <summary>When <c>true</c>, displays the active App Workspace or custom Virtual Desktop name in the System Tray tooltip/indicator.</summary>
    public bool ShowWorkspaceNameInMenuBar { get; init; } = false;
    public bool LaunchAtLogin { get; init; } = false;
    /// <summary>Windows process executable names (e.g. "notepad.exe") or window class names ignored by TesserGrid.</summary>
    public IReadOnlyList<string> ExcludedAppIdentifiers { get; init; } = [];
    public IReadOnlyDictionary<ShortcutAction, ShortcutBinding> Shortcuts { get; init; } =
        ShortcutCatalog.DefaultWindowsShortcuts();
    /// <summary>Actions explicitly cleared by the user so future schema migrations will not re-seed their defaults.</summary>
    public IReadOnlySet<ShortcutAction> ClearedShortcutActions { get; init; } = new HashSet<ShortcutAction>();

    public static AppSettings CreateDefault() => new();

    public static int SanitizeDragActivationDelayMs(int value) => Math.Clamp(value, 0, 500);

    public static double SanitizeOverlayOpacity(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0.4, 1.0) : 1.0;
}
