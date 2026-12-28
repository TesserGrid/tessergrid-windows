using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
        long? AssetSizeBytes = null) : UpdateCheckState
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

    public UpdateCheckState State { get; private set; } = new UpdateCheckState.Idle();
    public event Action<UpdateCheckState>? StateChanged;

    public bool IsBusy => State is UpdateCheckState.Checking
        or UpdateCheckState.Downloading
        or UpdateCheckState.Installing
        or UpdateCheckState.Relaunching;

    public UpdateCheckState.Available? AvailableRelease => State as UpdateCheckState.Available;

    public static bool CanInstallInPlace
    {
        get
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

    public async Task<UpdateCheckState> CheckForUpdatesAsync()
    {
        if (IsBusy) return State;
        SetState(new UpdateCheckState.Checking());
        try
        {
            using var response = await Http.GetAsync(LatestReleaseApiUrl);
            if ((int)response.StatusCode == 404)
            {
                return SetState(new UpdateCheckState.UpToDate(CurrentVersionString));
            }
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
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
                    AssetSizeBytes: info.AssetSizeBytes));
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

        var tempDir = Path.Combine(Path.GetTempPath(), $"TesserGrid-Update-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempDir);
            var zipPath = Path.Combine(tempDir, "update.zip");

            SetState(new UpdateCheckState.Downloading(release.TagName, 0, 0, release.AssetSizeBytes));

            using (var response = await Http.GetAsync(
                       release.DownloadUrl,
                       HttpCompletionOption.ResponseHeadersRead,
                       cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                var totalBytes = response.Content.Headers.ContentLength ?? release.AssetSizeBytes;
                await using var netStream = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var fileStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);

                var buffer = new byte[65536];
                long downloaded = 0;
                double lastProgress = 0;
                long lastBytes = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    downloaded += read;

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

            var extractedExePath = await Task.Run(() =>
            {
                if (!string.IsNullOrWhiteSpace(release.ExpectedSha256))
                {
                    using var fs = File.OpenRead(zipPath);
                    var hash = SHA256.HashData(fs);
                    var actualHex = Convert.ToHexString(hash).ToLowerInvariant();
                    if (!string.Equals(actualHex, release.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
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

            SetState(new UpdateCheckState.Relaunching(release.TagName));
            await Task.Delay(650, cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
            SetState(new UpdateCheckState.Failed($"Could not install update: {ex.Message}"));
            return false;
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
                exit 1
            }
            Start-Process -FilePath $DstExe
            Start-Sleep -Milliseconds 300
            Remove-Item -LiteralPath $TmpDir -Recurse -Force -ErrorAction SilentlyContinue
            """;
        File.WriteAllText(scriptPath, script);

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
        psi.ArgumentList.Add(currentPid.ToString());
        psi.ArgumentList.Add(sourceExePath);
        psi.ArgumentList.Add(targetExePath);
        psi.ArgumentList.Add(tempDir);

        Process.Start(psi);
    }

    private UpdateCheckState SetState(UpdateCheckState next)
    {
        State = next;
        StateChanged?.Invoke(next);
        return next;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"TesserGrid-Windows/{CurrentVersionString}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
