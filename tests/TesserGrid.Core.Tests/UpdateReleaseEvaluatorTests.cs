using TesserGrid.Core.Models;
using Xunit;

namespace TesserGrid.Core.Tests;

public sealed class UpdateReleaseEvaluatorTests
{
    [Fact]
    public void EvaluateWindowsReleaseJson_SelectsMatchingArchitectureZipAndValidatesUrlAndSha()
    {
        const string validSha = "43787fc2344382e148feafb9ff1df3dccd4e369a552edb536e9744fb09edea1f";
        var json = $$"""
        {
          "tag_name": "v0.3.0",
          "name": "TesserGrid for Windows v0.3.0",
          "html_url": "https://github.com/TesserGrid/tessergrid-windows/releases/tag/v0.3.0",
          "draft": false,
          "assets": [
            {
              "name": "TesserGrid-v0.3.0-win-x64.zip",
              "browser_download_url": "https://github.com/TesserGrid/tessergrid-windows/releases/download/v0.3.0/TesserGrid-v0.3.0-win-x64.zip",
              "size": 31457280,
              "digest": "sha256:{{validSha}}"
            },
            {
              "name": "TesserGrid-v0.3.0-win-arm64.zip",
              "browser_download_url": "https://github.com/TesserGrid/tessergrid-windows/releases/download/v0.3.0/TesserGrid-v0.3.0-win-arm64.zip",
              "size": 29360128,
              "digest": "sha256:{{validSha}}"
            }
          ]
        }
        """;

        var x64 = UpdateReleaseEvaluator.EvaluateWindowsReleaseJson(json, "0.2.0", isArm64: false);
        Assert.NotNull(x64.AvailableRelease);
        Assert.True(x64.AvailableRelease!.CanInstallDirectly);
        Assert.EndsWith("-win-x64.zip", x64.AvailableRelease.DownloadUrl);
        Assert.Equal(validSha, x64.AvailableRelease.ExpectedSha256);
        Assert.Equal(31457280, x64.AvailableRelease.AssetSizeBytes);

        var arm64 = UpdateReleaseEvaluator.EvaluateWindowsReleaseJson(json, "0.2.0", isArm64: true);
        Assert.NotNull(arm64.AvailableRelease);
        Assert.EndsWith("-win-arm64.zip", arm64.AvailableRelease!.DownloadUrl);

        // Same version -> UpToDate
        var upToDate = UpdateReleaseEvaluator.EvaluateWindowsReleaseJson(json, "0.3.0", isArm64: false);
        Assert.True(upToDate.IsUpToDate);
        Assert.Null(upToDate.AvailableRelease);
    }

    [Fact]
    public void EvaluateWindowsReleaseJson_RejectsUntrustedDownloadHostsAndInvalidSha()
    {
        const string evilJson = """
        {
          "tag_name": "v0.3.0",
          "html_url": "https://github.com/TesserGrid/tessergrid-windows/releases/tag/v0.3.0",
          "draft": false,
          "assets": [
            {
              "name": "TesserGrid-v0.3.0-win-x64.zip",
              "browser_download_url": "https://evil.example.com/TesserGrid.zip",
              "digest": "sha256:not-hex"
            }
          ]
        }
        """;

        var eval = UpdateReleaseEvaluator.EvaluateWindowsReleaseJson(evilJson, "0.2.0");
        Assert.NotNull(eval.AvailableRelease);
        Assert.False(eval.AvailableRelease!.CanInstallDirectly);
        Assert.Null(eval.AvailableRelease.DownloadUrl);
        Assert.Null(eval.AvailableRelease.ExpectedSha256);
    }

    [Fact]
    public void ProgressFormatters_RenderDownloadBytesInstallingAndRelaunchingMessages()
    {
        var dl = UpdateReleaseEvaluator.FormatDownloadProgress("v0.3.0", 0.5, 5_000_000, 10_000_000);
        Assert.Equal("Downloading v0.3.0… 5.0 MB of 10.0 MB (50%)", dl);

        var dlNoTotal = UpdateReleaseEvaluator.FormatDownloadProgress("v0.3.0", null, 512_000, null);
        Assert.Equal("Downloading v0.3.0… 512 KB", dlNoTotal);

        Assert.Equal("Verifying & installing v0.3.0…", UpdateReleaseEvaluator.FormatInstallingMessage("v0.3.0"));
        Assert.Equal("Relaunching TesserGrid…", UpdateReleaseEvaluator.FormatRelaunchingMessage());
    }
}
