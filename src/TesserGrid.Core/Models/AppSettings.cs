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
    public bool EnableDragToSnap { get; init; } = true;
    /// <summary>Default on Windows is Shift (matching FancyZones ergonomics without triggering the Start menu).</summary>
    public DragTriggerModifier DragTrigger { get; init; } = DragTriggerModifier.Shift;
    public SweepModifier SweepModifier { get; init; } = SweepModifier.Automatic;
    public double DividerSpanThreshold { get; init; } = 24;
    public bool EnableDividerAutoSpan { get; init; } = true;
    public bool EnableLinkedWindowResizing { get; init; } = true;
    public bool LockGridLayout { get; init; } = false;
    /// <summary>When <c>true</c>, displays the active App Workspace or custom Virtual Desktop name in the System Tray tooltip/indicator.</summary>
    public bool ShowWorkspaceNameInMenuBar { get; init; } = false;
    public bool LaunchAtLogin { get; init; } = false;
    /// <summary>Windows process executable names (e.g. "notepad.exe") or window class names ignored by TesserGrid.</summary>
    public IReadOnlyList<string> ExcludedAppIdentifiers { get; init; } = [];
    public IReadOnlyDictionary<ShortcutAction, ShortcutBinding> Shortcuts { get; init; } =
        ShortcutCatalog.DefaultWindowsShortcuts();

    public static AppSettings CreateDefault() => new();
}
