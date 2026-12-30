using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class DesktopShellSmokeFacts
{
    [Fact]
    public async Task WindowsDesktopShellBootsAgainstLiveKernelAndRendersMainAndSettings()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows desktop shell smoke E2E test requires Windows.");
            throw new PlatformNotSupportedException("Windows desktop shell smoke E2E test requires Windows.");
        }

        var ct = TestContext.Current.CancellationToken;
        var envDir = Environment.GetEnvironmentVariable("INTOCHAT_E2E_SCREENSHOT_DIR");
        var isTemp = string.IsNullOrWhiteSpace(envDir);
        var screenshotDir = isTemp
            ? Path.Combine(Path.GetTempPath(), "intochat-e2e-" + Guid.NewGuid().ToString("N")[..8])
            : envDir!;
        Directory.CreateDirectory(screenshotDir);

        try
        {
            await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
            await using var kernel = await KernelProcessHarness.StartAsync(
                new KernelProcessOptions
                {
                    OtlpEndpoint = otlp.Endpoint,
                    ExtraConfiguration = new Dictionary<string, string?>
                    {
                        ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                    },
                },
                ct);

            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.Reset();
            await using var desktop = new WindowsDesktopShellHarness();

            var mainProc = desktop.StartWindow(exePath, kernel);
            var mainShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                mainProc,
                Path.Combine(screenshotDir, "win-main-chat.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(mainShot.Width >= 400 && mainShot.Height >= 300);
            Assert.True(mainShot.DistinctColors > 8);

            var settingsProc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
            var settingsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                settingsProc,
                Path.Combine(screenshotDir, "win-settings.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(settingsShot.Width >= 400 && settingsShot.Height >= 300);
            Assert.True(settingsShot.DistinctColors > 8);

            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
            otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
            kernel.AssertZeroConsoleErrors();
        }
        finally
        {
            if (isTemp && Directory.Exists(screenshotDir))
            {
                try { Directory.Delete(screenshotDir, recursive: true); } catch (IOException) { }
            }
        }
    }
}
