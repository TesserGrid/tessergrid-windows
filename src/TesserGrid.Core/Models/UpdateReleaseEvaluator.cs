using System.Globalization;
using System.Text.Json;

namespace TesserGrid.Core.Models;

public sealed record UpdateReleaseInfo(
    string TagName,
    SemanticVersion Version,
    string Title,
    string ReleaseUrl,
    string? DownloadUrl = null,
    string? ExpectedSha256 = null,
    long? AssetSizeBytes = null,
    string? AssetName = null,
    string? Sha256SumsUrl = null)
{
    public bool CanInstallDirectly => !string.IsNullOrWhiteSpace(DownloadUrl);
}

public sealed record UpdateEvaluationResult(
    UpdateReleaseInfo? AvailableRelease,
    bool IsUpToDate,
    string? ErrorMessage);

public static class UpdateReleaseEvaluator
{
    public const string WindowsReleasesPageUrl =
        "https://github.com/TesserGrid/tessergrid-windows/releases";
    public const string AllowedWindowsDownloadPrefix =
        "https://github.com/TesserGrid/tessergrid-windows/releases/download/";
    public const string AllowedWindowsReleasePagePrefix =
        "https://github.com/TesserGrid/tessergrid-windows/";
    public const long MaxDownloadBytes = 250L * 1024 * 1024; // 250 MB safety cap
    public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);

    private static bool HasDotSegmentTraversal(string rawUrl)
    {
        var pathPart = rawUrl.Split(['?', '#'], 2)[0];
        foreach (var seg in pathPart.Split('/'))
        {
            string decoded;
            try
            {
                decoded = Uri.UnescapeDataString(seg);
            }
            catch
            {
                decoded = seg;
            }
            if (decoded is ".." or ".") return true;
        }
        return false;
    }

    public static bool IsAllowedDownloadUrl(string? url, string allowedPrefix = AllowedWindowsDownloadPrefix)
    {
        if (string.IsNullOrWhiteSpace(url) || HasDotSegmentTraversal(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        return string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
               string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) &&
               uri.AbsoluteUri.StartsWith(allowedPrefix, StringComparison.Ordinal);
    }

    public static bool IsAllowedReleasePageUrl(string? url, string allowedPrefix = AllowedWindowsReleasePagePrefix)
    {
        if (string.IsNullOrWhiteSpace(url) || HasDotSegmentTraversal(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        return string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) &&
               string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) &&
               uri.AbsoluteUri.StartsWith(allowedPrefix, StringComparison.Ordinal);
    }

    public static bool IsAutomaticCheckDue(DateTimeOffset? lastCheckUtc, DateTimeOffset? nowUtc = null)
    {
        if (!lastCheckUtc.HasValue) return true;
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        return now - lastCheckUtc.Value >= AutoCheckInterval;
    }

    public static string? ExtractSha256(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        var trimmed = digest.Trim();
        var hex = trimmed.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            ? trimmed["sha256:".Length..].ToLowerInvariant()
            : trimmed.ToLowerInvariant();
        if (hex.Length != 64) return null;
        foreach (var ch in hex)
        {
            if (!((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f')))
            {
                return null;
            }
        }
        return hex;
    }

    public static string? ParseSha256SumsText(string? text, string? assetName)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(assetName)) return null;
        var target = assetName.Trim();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length < 66) continue;
            var hexPart = line[..64];
            var validated = ExtractSha256(hexPart);
            if (validated is null) continue;
            var rest = line[64..].TrimStart();
            if (rest.StartsWith('*')) rest = rest[1..];
            if (rest.StartsWith("./", StringComparison.Ordinal)) rest = rest[2..];
            var baseName = Path.GetFileName(rest);
            if (string.Equals(rest, target, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(baseName, target, StringComparison.OrdinalIgnoreCase))
            {
                return validated;
            }
        }
        return null;
    }

    public static UpdateEvaluationResult EvaluateWindowsReleaseJson(
        string json,
        string currentVersionString,
        bool isArm64 = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new UpdateEvaluationResult(null, false, "Could not parse release metadata from GitHub.");
            }
            if (root.TryGetProperty("draft", out var draftEl) && draftEl.ValueKind == JsonValueKind.True)
            {
                return new UpdateEvaluationResult(null, false, "Could not parse release metadata from GitHub.");
            }

            var tag = root.TryGetProperty("tag_name", out var tagEl) && tagEl.ValueKind == JsonValueKind.String
                ? tagEl.GetString()
                : null;
            var rawHtmlUrl = root.TryGetProperty("html_url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String
                ? urlEl.GetString()
                : null;
            var title = root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(nameEl.GetString())
                ? nameEl.GetString()!
                : $"TesserGrid {tag}";

            if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(rawHtmlUrl) ||
                !SemanticVersion.TryParse(tag, out var remoteVersion))
            {
                return new UpdateEvaluationResult(null, false, "Could not parse release metadata from GitHub.");
            }
            var htmlUrl = IsAllowedReleasePageUrl(rawHtmlUrl) ? rawHtmlUrl! : WindowsReleasesPageUrl;

            var currentVersion = SemanticVersion.TryParse(currentVersionString, out var parsedCurrent)
                ? parsedCurrent
                : new SemanticVersion(0, 1, 0);

            if (remoteVersion <= currentVersion)
            {
                return new UpdateEvaluationResult(null, true, null);
            }

            var preferredSuffix = isArm64 ? "-win-arm64.zip" : "-win-x64.zip";
            var disallowedArchMarker = isArm64 ? "-win-x64" : "-win-arm64";
            string? assetName = null;
            string? downloadUrl = null;
            string? expectedSha256 = null;
            string? sha256SumsUrl = null;
            long? assetSizeBytes = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                JsonElement? preferred = null;
                JsonElement? fallback = null;
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    if (asset.ValueKind != JsonValueKind.Object) continue;
                    var name = asset.TryGetProperty("name", out var an) && an.ValueKind == JsonValueKind.String
                        ? an.GetString()
                        : null;
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        var sumsRawUrl = asset.TryGetProperty("browser_download_url", out var sumsEl) && sumsEl.ValueKind == JsonValueKind.String
                            ? sumsEl.GetString()
                            : null;
                        if (IsAllowedDownloadUrl(sumsRawUrl, AllowedWindowsDownloadPrefix))
                        {
                            sha256SumsUrl = sumsRawUrl;
                        }
                        continue;
                    }

                    if (preferred is null && name.EndsWith(preferredSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        preferred = asset;
                        continue;
                    }
                    if (fallback is null &&
                        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains(disallowedArchMarker, StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("-win-x86", StringComparison.OrdinalIgnoreCase))
                    {
                        fallback = asset;
                    }
                }

                var chosen = preferred ?? fallback;
                if (chosen.HasValue)
                {
                    assetName = chosen.Value.TryGetProperty("name", out var chosenNameEl) && chosenNameEl.ValueKind == JsonValueKind.String
                        ? chosenNameEl.GetString()
                        : null;
                    var rawUrl = chosen.Value.TryGetProperty("browser_download_url", out var dlEl) && dlEl.ValueKind == JsonValueKind.String
                        ? dlEl.GetString()
                        : null;
                    if (IsAllowedDownloadUrl(rawUrl, AllowedWindowsDownloadPrefix))
                    {
                        downloadUrl = rawUrl;
                    }
                    if (chosen.Value.TryGetProperty("digest", out var digEl) && digEl.ValueKind == JsonValueKind.String)
                    {
                        expectedSha256 = ExtractSha256(digEl.GetString());
                    }
                    if (chosen.Value.TryGetProperty("size", out var szEl) && szEl.ValueKind == JsonValueKind.Number && szEl.TryGetInt64(out var sz) && sz > 0)
                    {
                        assetSizeBytes = sz;
                    }
                }
            }

            var info = new UpdateReleaseInfo(
                TagName: tag,
                Version: remoteVersion,
                Title: title,
                ReleaseUrl: htmlUrl,
                DownloadUrl: downloadUrl,
                ExpectedSha256: expectedSha256,
                AssetSizeBytes: assetSizeBytes,
                AssetName: assetName,
                Sha256SumsUrl: sha256SumsUrl);

            return new UpdateEvaluationResult(info, false, null);
        }
        catch (Exception ex)
        {
            return new UpdateEvaluationResult(null, false, $"Could not parse release metadata: {ex.Message}");
        }
    }

    public static string FormatByteCount(long bytes)
    {
        var clamped = Math.Max(0, bytes);
        if (clamped >= 1_000_000_000)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", clamped / 1_000_000_000.0);
        }
        if (clamped >= 1_000_000)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", clamped / 1_000_000.0);
        }
        if (clamped >= 1_000)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0} KB", clamped / 1_000.0);
        }
        return $"{clamped} B";
    }

    public static string FormatDownloadProgress(string tagName, double? progress, long downloadedBytes, long? totalBytes)
    {
        if (totalBytes is > 0)
        {
            var ratio = progress ?? Math.Clamp((double)downloadedBytes / totalBytes.Value, 0.0, 1.0);
            var pct = (int)Math.Round(ratio * 100.0);
            return $"Downloading {tagName}… {FormatByteCount(downloadedBytes)} of {FormatByteCount(totalBytes.Value)} ({pct}%)";
        }
        if (downloadedBytes > 0)
        {
            return $"Downloading {tagName}… {FormatByteCount(downloadedBytes)}";
        }
        if (progress.HasValue)
        {
            var pct = (int)Math.Round(Math.Clamp(progress.Value, 0.0, 1.0) * 100.0);
            return $"Downloading {tagName}… {pct}%";
        }
        return $"Downloading {tagName}…";
    }

    public static string FormatInstallingMessage(string tagName) =>
        $"Verifying & installing {tagName}…";

    public static string FormatRelaunchingMessage() =>
        "Relaunching TesserGrid…";
}
