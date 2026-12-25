using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Wave0ThreeStageBaselineFacts
{
    [Fact]
    public async Task ColdBoot_DockerlessKernel_ServesMcp_WithZeroOtlpErrors()
    {
        var ct = TestContext.Current.CancellationToken;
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

        Assert.True(
            kernel.StartupDuration < TimeSpan.FromSeconds(20),
            $"Expected fast Dockerless local boot, actual={kernel.StartupDuration.TotalSeconds:F2}s");
        await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
        otlp.Reset();

        await using var mcp = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

        var tools = await mcp.ListToolsAsync(cancellationToken: ct);
        Assert.Contains(tools, static t => t.Name == "neurons_list");
        Assert.Contains(tools, static t => t.Name == "screen_list");
        Assert.Contains(tools, static t => t.Name == "screen_read");

        var screenList = await mcp.CallToolAsync("screen_list", new Dictionary<string, object?>(), cancellationToken: ct);
        Assert.False(screenList.IsError == true);
        var listText = string.Join('\n', screenList.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        using var listDoc = JsonDocument.Parse(listText);
        Assert.True(listDoc.RootElement.GetArrayLength() > 0);

        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
        kernel.AssertZeroConsoleErrors();
    }

    [Fact]
    public async Task WindowsDesktopShell_BootsAgainstLiveKernel_AndCapturesNonBlankMainAndSettingsScreenshots()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        var screenshotDir = Environment.GetEnvironmentVariable("INTOCHAT_E2E_SCREENSHOT_DIR")
            ?? Path.Combine(Path.GetTempPath(), "intochat-wave0-screenshots");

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
}
