using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using TesserGrid.Core.Models;

namespace TesserGrid.App.Native;

internal abstract record UpdateCheckState
{
    public sealed record Idle : UpdateCheckState;
    public sealed record Checking : UpdateCheckState;
    public sealed record UpToDate(string CurrentVersion) : UpdateCheckState;
    public sealed record Available(string LatestVersion, string ReleaseUrl) : UpdateCheckState;
    public sealed record Failed(string Message) : UpdateCheckState;
}

internal sealed class UpdateChecker
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/TesserGrid/tessergrid-windows/releases/latest";
    private const string FallbackReleasesPageUrl = "https://github.com/TesserGrid/tessergrid-windows/releases";

    private static readonly HttpClient Http = CreateHttpClient();

    public UpdateCheckState State { get; private set; } = new UpdateCheckState.Idle();
    public event Action<UpdateCheckState>? StateChanged;

    public static string CurrentVersionString
    {
        get
        {
            var info = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                var plus = info.IndexOf('+');
                return plus > 0 ? info[..plus] : info;
            }
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is not null ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "0.1.0";
        }
    }

    public async Task<UpdateCheckState> CheckForUpdatesAsync()
    {
        SetState(new UpdateCheckState.Checking());
        try
        {
            using var response = await Http.GetAsync(LatestReleaseApiUrl);
            if ((int)response.StatusCode == 404)
            {
                return SetState(new UpdateCheckState.UpToDate(CurrentVersionString));
            }
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
            var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() : FallbackReleasesPageUrl;
            if (string.IsNullOrWhiteSpace(tag))
            {
                return SetState(new UpdateCheckState.Failed("Latest release response did not include a version tag."));
            }

            if (SemanticVersion.TryParse(CurrentVersionString, out var current) &&
                SemanticVersion.TryParse(tag, out var latest))
            {
                if (latest > current)
                {
                    return SetState(new UpdateCheckState.Available(latest.ToString(), htmlUrl ?? FallbackReleasesPageUrl));
                }
                return SetState(new UpdateCheckState.UpToDate(CurrentVersionString));
            }

            var cleanTag = tag.TrimStart('v', 'V');
            if (!string.Equals(cleanTag, CurrentVersionString, StringComparison.OrdinalIgnoreCase))
            {
                return SetState(new UpdateCheckState.Available(cleanTag, htmlUrl ?? FallbackReleasesPageUrl));
            }
            return SetState(new UpdateCheckState.UpToDate(CurrentVersionString));
        }
        catch (Exception ex)
        {
            return SetState(new UpdateCheckState.Failed($"Could not check for updates: {ex.Message}"));
        }
    }

    private UpdateCheckState SetState(UpdateCheckState next)
    {
        State = next;
        StateChanged?.Invoke(next);
        return next;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"TesserGrid-Windows/{CurrentVersionString}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
