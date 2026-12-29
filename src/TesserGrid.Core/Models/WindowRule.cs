namespace TesserGrid.Core.Models;

/// <summary>
/// A per-application auto-snap rule that automatically places newly opened windows
/// into a preferred tile (and optional display/layout) on launch or window creation.
/// </summary>
public sealed record WindowRule
{
    public const int MaxTileIndex = 36;

    public required string Id { get; init; }
    /// <summary>Target application identifier (Windows exe name e.g. "wt.exe", Linux WM_CLASS, or macOS bundle ID).</summary>
    public required string AppIdentifier { get; init; }
    /// <summary>Optional case-insensitive substring matched against the window's title (<c>null</c> matches any title).</summary>
    public string? WindowTitleContains { get; init; }
    /// <summary>1-based tile index (<c>1..36</c>) in the resolved grid layout.</summary>
    public int TileIndex { get; init; } = 1;
    /// <summary>Optional <see cref="GridLayout.Id"/> used when snapping this rule (<c>null</c> uses the active layout).</summary>
    public string? LayoutId { get; init; }
    /// <summary>Optional stable display identifier (<c>null</c> uses whichever display the window opens on).</summary>
    public string? DisplayId { get; init; }
    /// <summary>Whether this rule is currently active.</summary>
    public bool IsEnabled { get; init; } = true;

    public static WindowRule Create(
        string appIdentifier,
        string? id = null,
        string? windowTitleContains = null,
        int tileIndex = 1,
        string? layoutId = null,
        string? displayId = null,
        bool isEnabled = true)
    {
        var resolvedId = string.IsNullOrWhiteSpace(id)
            ? Guid.NewGuid().ToString("D").ToUpperInvariant()
            : id.Trim();
        var trimmedApp = (appIdentifier ?? string.Empty).Trim();
        var trimmedTitle = windowTitleContains?.Trim();
        var trimmedLayout = layoutId?.Trim();
        var trimmedDisplay = displayId?.Trim();

        return new WindowRule
        {
            Id = resolvedId,
            AppIdentifier = trimmedApp,
            WindowTitleContains = string.IsNullOrEmpty(trimmedTitle) ? null : trimmedTitle,
            TileIndex = Math.Clamp(tileIndex, 1, MaxTileIndex),
            LayoutId = string.IsNullOrEmpty(trimmedLayout) ? null : trimmedLayout,
            DisplayId = string.IsNullOrEmpty(trimmedDisplay) ? null : trimmedDisplay,
            IsEnabled = isEnabled,
        };
    }

    public bool Matches(string? candidateAppId, string? windowTitle)
    {
        if (!IsEnabled || string.IsNullOrEmpty(AppIdentifier) || string.IsNullOrWhiteSpace(candidateAppId))
        {
            return false;
        }
        if (!string.Equals(candidateAppId.Trim(), AppIdentifier, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!string.IsNullOrEmpty(WindowTitleContains))
        {
            if (string.IsNullOrEmpty(windowTitle) ||
                !windowTitle.Contains(WindowTitleContains, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }
}
