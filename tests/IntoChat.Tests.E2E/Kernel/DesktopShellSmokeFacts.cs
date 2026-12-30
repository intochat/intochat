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
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        using var screenshots = E2EScreenshotDirectory.Create("intochat-e2e-");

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
        await using (var desktop = new WindowsDesktopShellHarness())
        {
            var mainProc = desktop.StartWindow(exePath, kernel);
            var mainShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                mainProc,
                screenshots.FilePath("win-main-chat.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(mainShot.Width >= 400 && mainShot.Height >= 300);
            Assert.True(mainShot.DistinctColors > 8);

            var settingsProc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
            var settingsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                settingsProc,
                screenshots.FilePath("win-settings.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(settingsShot.Width >= 400 && settingsShot.Height >= 300);
            Assert.True(settingsShot.DistinctColors > 8);
        }

        await otlp.WaitForDrainAsync(kernel, ct: ct);
        otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
        kernel.AssertZeroConsoleErrors();
    }
}
