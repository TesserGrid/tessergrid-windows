namespace TesserGrid.Core.Models;

/// <summary>
/// A user-defined named App Workspace (e.g. "Work", "Comms", "Personal") pairing a name,
/// icon symbol, optional grid layout, optional assigned applications, focus mode, and global hotkey.
/// </summary>
public sealed record LogicalWorkspace
{
    public static readonly IReadOnlyList<string> RecommendedSymbols =
    [
        "briefcase.fill",
        "bubble.left.and.bubble.right.fill",
        "house.fill",
        "hammer.fill",
        "terminal.fill",
        "sparkles",
        "paintbrush.fill",
        "book.fill",
        "music.note",
        "globe",
    ];

    public required string Id { get; init; }
    public required string Name { get; init; }
    public string SymbolName { get; init; } = "briefcase.fill";
    /// <summary>Optional <see cref="GridLayout.Id"/> automatically applied when activating this workspace.</summary>
    public string? LayoutId { get; init; }
    /// <summary>Application identifiers (process exe names / class names / bundle IDs) belonging to this workspace.</summary>
    public IReadOnlyList<string> AssignedAppIdentifiers { get; init; } = [];
    /// <summary>When <c>true</c> and <see cref="AssignedAppIdentifiers"/> is non-empty, minimizes other regular apps on switch.</summary>
    public bool HideOtherApps { get; init; } = true;
    /// <summary>Optional global keyboard shortcut (e.g., <c>Alt+W</c>) to switch straight to this workspace.</summary>
    public ShortcutBinding? Shortcut { get; init; }
    /// <summary>Optional global keyboard shortcut (e.g., <c>Shift+Alt+W</c>) to send the focused window's app into this workspace.</summary>
    public ShortcutBinding? MoveWindowShortcut { get; init; }

    /// <summary>Trimmed display name with a clean fallback if the user cleared the text field.</summary>
    public string DisplayName
    {
        get
        {
            var trimmed = (Name ?? string.Empty).Trim();
            return trimmed.Length > 0 ? trimmed : "Workspace";
        }
    }

    public static LogicalWorkspace Create(
        string name,
        string? id = null,
        string? symbolName = null,
        string? layoutId = null,
        IEnumerable<string>? assignedAppIdentifiers = null,
        bool hideOtherApps = true,
        ShortcutBinding? shortcut = null,
        ShortcutBinding? moveWindowShortcut = null)
    {
        var resolvedId = string.IsNullOrWhiteSpace(id)
            ? Guid.NewGuid().ToString("D").ToUpperInvariant()
            : id.Trim();
        var resolvedSymbol = string.IsNullOrWhiteSpace(symbolName)
            ? "briefcase.fill"
            : symbolName.Trim();
        var resolvedLayoutId = string.IsNullOrWhiteSpace(layoutId)
            ? null
            : layoutId.Trim();
        var resolvedShortcut = shortcut is not null &&
                               shortcut.Modifiers.HasAny &&
                               !string.IsNullOrWhiteSpace(shortcut.Key)
            ? shortcut
            : null;
        var resolvedMoveShortcut = moveWindowShortcut is not null &&
                                   moveWindowShortcut.Modifiers.HasAny &&
                                   !string.IsNullOrWhiteSpace(moveWindowShortcut.Key)
            ? moveWindowShortcut
            : null;

        return new LogicalWorkspace
        {
            Id = resolvedId,
            Name = name ?? string.Empty,
            SymbolName = resolvedSymbol,
            LayoutId = resolvedLayoutId,
            AssignedAppIdentifiers = NormalizeAppIdentifiers(assignedAppIdentifiers),
            HideOtherApps = hideOtherApps,
            Shortcut = resolvedShortcut,
            MoveWindowShortcut = resolvedMoveShortcut,
        };
    }

    public static List<string> NormalizeAppIdentifiers(IEnumerable<string>? raw)
    {
        if (raw is null) return [];
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in raw)
        {
            var trimmed = item?.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                unique.Add(trimmed);
            }
        }
        return unique.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
