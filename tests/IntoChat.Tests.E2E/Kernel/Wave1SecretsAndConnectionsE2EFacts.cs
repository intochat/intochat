using System.Text.Json;
using IntoChat.Tests.Browser.Scenarios;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

/// <summary>
/// Wave 1 3-stage E2E verification:
/// Stage 2: Live /mcp user-activity simulation against IntoChat.Kernel with OtlpZeroErrorCollector.
/// Stage 3A: Live Flutter Web screenshots (web-main-chat.png, web-settings.png) via Playwright.
/// Stage 3B: Live Windows Desktop Flutter UI screenshots (win-main-chat.png, win-settings.png).
/// </summary>
public sealed class Wave1SecretsAndConnectionsE2EFacts(WarmBrowserFixture browser)
{
    private static readonly string ScreenshotDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".gemini", "antigravity", "brain", "52103d50-7620-4fd3-81b7-0aed44b78732",
        "scratch", ".agents", "intochat-arch-delivery", "slices", "wave1-secrets-http", "screenshots");

    [Fact]
    public async Task Wave1_Stage2McpAndStage3WebAndWindows_ZeroErrorsAndRenderedScreenshots()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(ScreenshotDir);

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

        await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
        otlp.Reset();

        // Stage 2: Live /mcp user-activity simulation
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

        var screenList = await mcp.CallToolAsync("screen_list", new Dictionary<string, object?>(), cancellationToken: ct);
        Assert.False(screenList.IsError == true);
        var listText = string.Join('\n', screenList.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        using var listDoc = JsonDocument.Parse(listText);
        Assert.True(listDoc.RootElement.GetArrayLength() > 0);

        await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
        otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
        kernel.AssertZeroConsoleErrors();

        // Stage 3A: Live Flutter Web screenshots via Playwright + WebShellOrigin
        var webBundlePath = Path.Combine(TestHome.RepoRoot(), "ui", "build", "web");
        Assert.True(File.Exists(Path.Combine(webBundlePath, "main.dart.js")), $"Missing Flutter Web bundle at '{webBundlePath}'.");

        var originPort = WebShellOrigin.FreePort();
        var origin = $"http://127.0.0.1:{originPort}";
        await using var webOrigin = await WebShellOrigin.StartAsync(
            origin,
            webBundlePath,
            kernel.BaseAddress.ToString().TrimEnd('/'),
            ct);

        await using var context = await browser.NewContextAsync(1440, 900, ct);
        var mainPage = await context.NewPageAsync();
        await mainPage.GotoAsync(WebShellOrigin.ShellUrl(origin, kernel.PresenceToken), new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
        await mainPage.WaitForSelectorAsync("flt-glass-pane, flutter-view, canvas", new() { Timeout = 30_000 });
        await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
        var webMainPath = Path.Combine(ScreenshotDir, "web-main-chat.png");
        await mainPage.ScreenshotAsync(new() { Path = webMainPath, FullPage = false });
        Assert.True(new FileInfo(webMainPath).Length > 10_000);

        // Open Settings via keyboard shortcut (Ctrl+,) on the live Flutter Web shell
        await mainPage.Keyboard.PressAsync("Control+,");
        await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
        var webSettingsPath = Path.Combine(ScreenshotDir, "web-settings.png");
        await mainPage.ScreenshotAsync(new() { Path = webSettingsPath, FullPage = false });
        Assert.True(new FileInfo(webSettingsPath).Length > 10_000);

        // Stage 3B: Live Windows Desktop Shell screenshot verification
        if (OperatingSystem.IsWindows())
        {
            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await using var desktop = new WindowsDesktopShellHarness();

            var mainProc = desktop.StartWindow(exePath, kernel);
            var mainShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                mainProc,
                Path.Combine(ScreenshotDir, "win-main-chat.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(mainShot.Width >= 400 && mainShot.Height >= 300 && mainShot.DistinctColors > 8);

            var settingsProc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
            var settingsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                settingsProc,
                Path.Combine(ScreenshotDir, "win-settings.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(settingsShot.Width >= 400 && settingsShot.Height >= 300 && settingsShot.DistinctColors > 8);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
        kernel.AssertZeroConsoleErrors();
    }
}
