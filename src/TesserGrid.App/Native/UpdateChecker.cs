using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using TesserGrid.Core.Models;

namespace TesserGrid.App.Native;

internal abstract record UpdateCheckState
{
    public sealed record Idle : UpdateCheckState;
    public sealed record Checking : UpdateCheckState;
    public sealed record UpToDate(string CurrentVersion) : UpdateCheckState;
    public sealed record Available(
        string LatestVersion,
        string TagName,
        string ReleaseUrl,
        string? DownloadUrl = null,
        string? ExpectedSha256 = null,
        long? AssetSizeBytes = null,
        string? AssetName = null,
        string? Sha256SumsUrl = null) : UpdateCheckState
    {
        public bool CanInstallDirectly => !string.IsNullOrWhiteSpace(DownloadUrl);
    }
    public sealed record Downloading(
        string TagName,
        double? Progress,
        long DownloadedBytes,
        long? TotalBytes) : UpdateCheckState;
    public sealed record Installing(string TagName) : UpdateCheckState;
    public sealed record Relaunching(string TagName) : UpdateCheckState;
    public sealed record Failed(string Message) : UpdateCheckState;
}

internal sealed class UpdateChecker
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/TesserGrid/tessergrid-windows/releases/latest";
    public const string FallbackReleasesPageUrl = "https://github.com/TesserGrid/tessergrid-windows/releases";

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly Lazy<bool> CachedCanInstallInPlace = new(ProbeCanInstallInPlace);

    private int _isInstalling;

    public UpdateCheckState State { get; private set; } = new UpdateCheckState.Idle();
    public event Action<UpdateCheckState>? StateChanged;

    public bool IsBusy => State is UpdateCheckState.Checking
        or UpdateCheckState.Downloading
        or UpdateCheckState.Installing
        or UpdateCheckState.Relaunching;

    public UpdateCheckState.Available? AvailableRelease => State as UpdateCheckState.Available;

    public static bool CanInstallInPlace => CachedCanInstallInPlace.Value;

    private static bool ProbeCanInstallInPlace()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var dir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
        try
        {
            var probe = Path.Combine(dir, $".tessergrid-write-test-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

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

    public async Task CheckAutomaticallyIfDueAsync(bool enabled)
    {
        if (!enabled || IsBusy) return;
        var stampPath = GetLastAutoCheckStampPath();
        DateTimeOffset? lastCheck = null;
        try
        {
            if (File.Exists(stampPath) &&
                long.TryParse(File.ReadAllText(stampPath).Trim(), out var unixSec) &&
                unixSec > 0)
            {
                lastCheck = DateTimeOffset.FromUnixTimeSeconds(unixSec);
            }
        }
        catch
        {
            // Ignore unreadable stamp
        }

        if (!UpdateReleaseEvaluator.IsAutomaticCheckDue(lastCheck)) return;

        var result = await CheckForUpdatesAsync();
        if (result is UpdateCheckState.UpToDate or UpdateCheckState.Available)
        {
            try
            {
                var dir = Path.GetDirectoryName(stampPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(stampPath, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
            }
            catch
            {
                // Ignore stamp write failure
            }
        }
        else if (result is UpdateCheckState.Failed)
        {
            // Do not suppress retries for 24h or surface an unrequested error on transient offline startup.
            SetState(new UpdateCheckState.Idle());
        }
    }

    private static string GetLastAutoCheckStampPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }
        return Path.Combine(appData, "TesserGrid", "last-update-check.txt");
    }

    public async Task<UpdateCheckState> CheckForUpdatesAsync()
    {
        if (IsBusy) return State;
        SetState(new UpdateCheckState.Checking());
        try
        {
            using var checkCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await Http.GetAsync(LatestReleaseApiUrl, checkCts.Token);
            if ((int)response.StatusCode == 404)
            {
                return SetState(new UpdateCheckState.UpToDate(CurrentVersionString));
            }
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(checkCts.Token);
            var isArm64 = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
            var eval = UpdateReleaseEvaluator.EvaluateWindowsReleaseJson(json, CurrentVersionString, isArm64);

            if (eval.AvailableRelease is not null)
            {
                var info = eval.AvailableRelease;
                return SetState(new UpdateCheckState.Available(
                    LatestVersion: info.Version.ToString(),
                    TagName: info.TagName,
                    ReleaseUrl: info.ReleaseUrl,
                    DownloadUrl: info.DownloadUrl,
                    ExpectedSha256: info.ExpectedSha256,
                    AssetSizeBytes: info.AssetSizeBytes,
                    AssetName: info.AssetName,
                    Sha256SumsUrl: info.Sha256SumsUrl));
            }
            if (eval.IsUpToDate)
            {
                return SetState(new UpdateCheckState.UpToDate(CurrentVersionString));
            }
            return SetState(new UpdateCheckState.Failed(eval.ErrorMessage ?? "Could not parse release metadata."));
        }
        catch (Exception ex)
        {
            return SetState(new UpdateCheckState.Failed($"Could not check for updates: {ex.Message}"));
        }
    }

    /// <summary>
    /// Downloads the portable release ZIP with live progress, verifies SHA-256, extracts the new binary,
    /// displays the Relaunching state, and launches a detached PowerShell helper to swap and restart.
    /// </summary>
    public async Task<bool> InstallUpdateAsync(
        UpdateCheckState.Available release,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref _isInstalling, 1, 0) != 0)
        {
            return false;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"TesserGrid-Update-{Guid.NewGuid():N}");
        var helperLaunched = false;
        try
        {
            if (string.IsNullOrWhiteSpace(release.DownloadUrl) ||
                !UpdateReleaseEvaluator.IsAllowedDownloadUrl(release.DownloadUrl))
            {
                SetState(new UpdateCheckState.Failed("The update download URL is not from the official TesserGrid repository."));
                return false;
            }

            var currentExePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExePath) || !CanInstallInPlace)
            {
                SetState(new UpdateCheckState.Failed("Move TesserGrid.exe to a writable folder to enable one-click in-app updates."));
                return false;
            }

            Directory.CreateDirectory(tempDir);
            var zipPath = Path.Combine(tempDir, "update.zip");

            SetState(new UpdateCheckState.Downloading(release.TagName, 0, 0, release.AssetSizeBytes));

            using (var dlTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                dlTimeoutCts.CancelAfter(TimeSpan.FromMinutes(10));
                using var response = await Http.GetAsync(
                    release.DownloadUrl,
                    HttpCompletionOption.ResponseHeadersRead,
                    dlTimeoutCts.Token);
                response.EnsureSuccessStatusCode();
                var headerLength = response.Content.Headers.ContentLength;
                if (headerLength > UpdateReleaseEvaluator.MaxDownloadBytes)
                {
                    throw new InvalidOperationException("Update download exceeded the 250 MB safety limit.");
                }
                var totalBytes = headerLength ?? release.AssetSizeBytes;
                await using var netStream = await response.Content.ReadAsStreamAsync(dlTimeoutCts.Token);
                await using var fileStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);

                var buffer = new byte[65536];
                long downloaded = 0;
                double lastProgress = 0;
                long lastBytes = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer, dlTimeoutCts.Token)) > 0)
                {
                    downloaded += read;
                    if (downloaded > UpdateReleaseEvaluator.MaxDownloadBytes)
                    {
                        throw new InvalidOperationException("Update download exceeded the 250 MB safety limit.");
                    }
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), dlTimeoutCts.Token);

                    if (totalBytes is > 0)
                    {
                        var progress = Math.Clamp((double)downloaded / totalBytes.Value, 0.0, 1.0);
                        if (progress - lastProgress >= 0.02 || downloaded - lastBytes >= 131_072 || downloaded == totalBytes.Value)
                        {
                            lastProgress = progress;
                            lastBytes = downloaded;
                            SetState(new UpdateCheckState.Downloading(release.TagName, progress, downloaded, totalBytes));
                        }
                    }
                    else if (downloaded - lastBytes >= 131_072)
                    {
                        lastBytes = downloaded;
                        SetState(new UpdateCheckState.Downloading(release.TagName, null, downloaded, null));
                    }
                }
                SetState(new UpdateCheckState.Downloading(
                    release.TagName,
                    totalBytes is > 0 ? 1.0 : null,
                    downloaded,
                    totalBytes ?? downloaded));
            }

            SetState(new UpdateCheckState.Installing(release.TagName));

            var expectedSha256 = release.ExpectedSha256;
            if (string.IsNullOrWhiteSpace(expectedSha256) &&
                !string.IsNullOrWhiteSpace(release.Sha256SumsUrl) &&
                !string.IsNullOrWhiteSpace(release.AssetName))
            {
                using var sumsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                sumsCts.CancelAfter(TimeSpan.FromSeconds(20));
                using var sumsResp = await Http.GetAsync(release.Sha256SumsUrl, sumsCts.Token);
                if (sumsResp.IsSuccessStatusCode)
                {
                    var sumsText = await sumsResp.Content.ReadAsStringAsync(sumsCts.Token);
                    expectedSha256 = UpdateReleaseEvaluator.ParseSha256SumsText(sumsText, release.AssetName);
                }
            }

            if (string.IsNullOrWhiteSpace(expectedSha256))
            {
                throw new InvalidOperationException("Update SHA-256 checksum unavailable; aborting install for safety.");
            }

            var verifiedSha = expectedSha256;
            var extractedExePath = await Task.Run(() =>
            {
                using (var fs = File.OpenRead(zipPath))
                {
                    var hash = SHA256.HashData(fs);
                    var actualHex = Convert.ToHexString(hash).ToLowerInvariant();
                    if (!string.Equals(actualHex, verifiedSha, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("Downloaded update failed SHA-256 checksum verification.");
                    }
                }

                var extractDir = Path.Combine(tempDir, "extracted");
                ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
                var foundExe = Directory.GetFiles(extractDir, "TesserGrid.exe", SearchOption.AllDirectories).FirstOrDefault()
                               ?? Directory.GetFiles(extractDir, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (string.IsNullOrWhiteSpace(foundExe))
                {
                    throw new InvalidOperationException("The downloaded archive did not contain TesserGrid.exe.");
                }
                return foundExe;
            }, cancellationToken);

            LaunchSwapAndRelaunchHelper(
                Environment.ProcessId,
                extractedExePath,
                currentExePath,
                tempDir);
            helperLaunched = true;

            SetState(new UpdateCheckState.Relaunching(release.TagName));
            await Task.Delay(650, CancellationToken.None);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !helperLaunched)
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
            SetState(release);
            return false;
        }
        catch (Exception ex)
        {
            if (!helperLaunched)
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
            }
            SetState(new UpdateCheckState.Failed($"Could not install update: {ex.Message}"));
            return false;
        }
        finally
        {
            Interlocked.Exchange(ref _isInstalling, 0);
        }
    }

    private static void LaunchSwapAndRelaunchHelper(
        int currentPid,
        string sourceExePath,
        string targetExePath,
        string tempDir)
    {
        var scriptPath = Path.Combine(tempDir, "apply-update.ps1");
        var script = """
            param([int]$PidToWait, [string]$SrcExe, [string]$DstExe, [string]$TmpDir)
            $ErrorActionPreference = 'Stop'
            for ($i = 0; $i -lt 150; $i++) {
                if (-not (Get-Process -Id $PidToWait -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 100
            }
            if (Get-Process -Id $PidToWait -ErrorAction SilentlyContinue) {
                Remove-Item -LiteralPath $TmpDir -Recurse -Force -ErrorAction SilentlyContinue
                exit 1
            }
            $backup = "$DstExe.previous-$PID"
            if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue }
            try {
                if (Test-Path -LiteralPath $DstExe) {
                    Move-Item -LiteralPath $DstExe -Destination $backup -Force
                }
                Move-Item -LiteralPath $SrcExe -Destination $DstExe -Force
                if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue }
            } catch {
                if (Test-Path -LiteralPath $backup) {
                    Move-Item -LiteralPath $backup -Destination $DstExe -Force -ErrorAction SilentlyContinue
                }
                Remove-Item -LiteralPath $TmpDir -Recurse -Force -ErrorAction SilentlyContinue
                exit 1
            }
            Start-Process -FilePath $DstExe
            Start-Sleep -Milliseconds 300
            Remove-Item -LiteralPath $TmpDir -Recurse -Force -ErrorAction SilentlyContinue
            """;
        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptPath);
        psi.ArgumentList.Add("-PidToWait");
        psi.ArgumentList.Add(currentPid.ToString());
        psi.ArgumentList.Add("-SrcExe");
        psi.ArgumentList.Add(sourceExePath);
        psi.ArgumentList.Add("-DstExe");
        psi.ArgumentList.Add(targetExePath);
        psi.ArgumentList.Add("-TmpDir");
        psi.ArgumentList.Add(tempDir);

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to launch PowerShell update helper.");
    }

    private UpdateCheckState SetState(UpdateCheckState next)
    {
        State = next;
        StateChanged?.Invoke(next);
        return next;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"TesserGrid-Windows/{CurrentVersionString}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
