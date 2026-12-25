using System.Text.Json;
using IntoChat.Tests.Browser.Scenarios;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

/// <summary>
/// Wave 3 3-stage E2E verification:
/// Stage 2: Live /mcp tool discovery &amp; durable state mutation, extracted Wave 3B standalone software
/// apps (calculator, tasks, markdraw, gallery, data-studio, settings, marketplace) view rendering,
/// SQLite WAL kill/restart durability, 0 OTLP errors, and 0 console errors.
/// Stage 3A: Live Flutter Web screenshots against the restarted Kernel.
/// Stage 3B: Live Windows Desktop Flutter screenshots (main chat, settings, standalone tasks app).
/// </summary>
public sealed class Wave3DecompositionAndRatchetsE2EFacts(WarmBrowserFixture browser)
{
    private static readonly string ScreenshotDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".gemini", "antigravity", "brain", "52103d50-7620-4fd3-81b7-0aed44b78732",
        "scratch", ".agents", "intochat-arch-delivery", "slices", "wave3d-namespace-purification-and-e2e", "screenshots");

    private static readonly string[] ExtractedAppIds =
        ["calculator", "tasks", "markdraw", "gallery", "data-studio", "settings", "marketplace"];

    [Fact]
    public async Task Wave3_ExtractedSoftwareAppsAndRestartDurability_PassAllThreeStagesWithZeroErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(ScreenshotDir);

        using var home = new TestHome();
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);

        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:Provider"] = "sqlite",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
        };

        const string expectedBio = "Wave3-All-10-Ratchets-Zero";
        var dbPath = Path.Combine(home.Path, "state", "orleans.db");

        // Boot #1: MCP tool discovery, durable state mutation, and extracted app view verification
        await using (var kernel1 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = home,
                KeepHomeOnDispose = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.Reset();

            await using var mcp1 = await McpClient.CreateAsync(
                new HttpClientTransport(new HttpClientTransportOptions
                {
                    Endpoint = new Uri(kernel1.BaseAddress, $"/brains/{kernel1.Scope}/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                }, kernel1.Client, ownsHttpClient: false),
                cancellationToken: ct);

            var tools = await mcp1.ListToolsAsync(cancellationToken: ct);
            Assert.NotEmpty(tools);

            var setBio = await mcp1.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "os.profile",
                    ["key"] = $"{kernel1.Scope}/default",
                    ["method"] = "SetBio",
                    ["arguments"] = JsonSerializer.Serialize(new object[] { "owner", expectedBio, Array.Empty<string>() }),
                },
                cancellationToken: ct);
            Assert.False(setBio.IsError == true, ExtractText(setBio));

            foreach (var appId in ExtractedAppIds)
            {
                using var resp = await kernel1.Client.GetAsync($"/brains/{kernel1.Scope}/apps/{appId}/view", ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                Assert.True(resp.IsSuccessStatusCode, $"Expected HTTP 200 from /apps/{appId}/view, got {(int)resp.StatusCode}: {body}");
                Assert.False(string.IsNullOrWhiteSpace(body), $"Expected non-empty view payload for app '{appId}'.");
            }

            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at '{dbPath}'.");
            Assert.True(new FileInfo(dbPath).Length > 0);

            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.AssertZeroErrors(kernel1.ReadDiagnostics(), includeClientSpans: false);
            kernel1.AssertZeroConsoleErrors();

            await kernel1.KillAsync(ct);
            Assert.True(kernel1.HasExited);
        }

        // Boot #2: restart fresh Kernel on the same TestHome and verify durability + Stage 3 screenshots
        otlp.Reset();
        await using var kernel2 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = home,
                KeepHomeOnDispose = false,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct);

        await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
        otlp.Reset();

        await using var mcp2 = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel2.BaseAddress, $"/brains/{kernel2.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel2.Client, ownsHttpClient: false),
            cancellationToken: ct);

        var read2 = await mcp2.CallToolAsync(
            "neurons_call",
            new Dictionary<string, object?>
            {
                ["contract"] = "os.profile",
                ["key"] = $"{kernel2.Scope}/default",
                ["method"] = "Read",
                ["arguments"] = "[]",
            },
            cancellationToken: ct);
        Assert.False(read2.IsError == true, ExtractText(read2));
        Assert.Contains(expectedBio, ExtractText(read2), StringComparison.Ordinal);

        foreach (var appId in new[] { "tasks", "calculator" })
        {
            using var resp = await kernel2.Client.GetAsync($"/brains/{kernel2.Scope}/apps/{appId}/view", ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            Assert.True(resp.IsSuccessStatusCode, $"Expected HTTP 200 post-restart from /apps/{appId}/view, got {(int)resp.StatusCode}: {body}");
        }

        // Stage 3A: Live Flutter Web screenshots against restarted kernel2
        var webBundlePath = Path.Combine(TestHome.RepoRoot(), "ui", "build", "web");
        Assert.True(File.Exists(Path.Combine(webBundlePath, "main.dart.js")), $"Missing Flutter Web bundle at '{webBundlePath}'.");

        var originPort = WebShellOrigin.FreePort();
        var origin = $"http://127.0.0.1:{originPort}";
        await using var webOrigin = await WebShellOrigin.StartAsync(
            origin,
            webBundlePath,
            kernel2.BaseAddress.ToString().TrimEnd('/'),
            ct);

        await using var context = await browser.NewContextAsync(1440, 900, ct);
        var mainPage = await context.NewPageAsync();
        await mainPage.GotoAsync(WebShellOrigin.ShellUrl(origin, kernel2.PresenceToken), new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
        await mainPage.WaitForSelectorAsync("flt-glass-pane, flutter-view, canvas", new() { Timeout = 30_000 });
        await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
        var webMainPath = Path.Combine(ScreenshotDir, "web-main-chat.png");
        await mainPage.ScreenshotAsync(new() { Path = webMainPath, FullPage = false });
        Assert.True(new FileInfo(webMainPath).Length > 10_000);

        await mainPage.Keyboard.PressAsync("Control+,");
        await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
        var webSettingsPath = Path.Combine(ScreenshotDir, "web-settings.png");
        await mainPage.ScreenshotAsync(new() { Path = webSettingsPath, FullPage = false });
        Assert.True(new FileInfo(webSettingsPath).Length > 10_000);

        // Stage 3B: Live Windows Desktop screenshots against restarted kernel2
        if (OperatingSystem.IsWindows())
        {
            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await using var desktop = new WindowsDesktopShellHarness();

            var mainProc = desktop.StartWindow(exePath, kernel2);
            await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
            var mainShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                mainProc,
                Path.Combine(ScreenshotDir, "win-main-chat.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(mainShot.Width >= 400 && mainShot.Height >= 300 && mainShot.DistinctColors > 8);

            var settingsProc = desktop.StartWindow(exePath, kernel2, windowApp: "settings");
            await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
            var settingsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                settingsProc,
                Path.Combine(ScreenshotDir, "win-settings.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(settingsShot.Width >= 400 && settingsShot.Height >= 300 && settingsShot.DistinctColors > 8);

            var tasksProc = desktop.StartWindow(exePath, kernel2, windowApp: "tasks");
            await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
            var tasksShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                tasksProc,
                Path.Combine(ScreenshotDir, "win-tasks.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(tasksShot.Width >= 400 && tasksShot.Height >= 300 && tasksShot.DistinctColors > 8);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        otlp.AssertZeroErrors(kernel2.ReadDiagnostics(), includeClientSpans: false);
        kernel2.AssertZeroConsoleErrors();
    }

    private static string ExtractText(CallToolResult result)
        => string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
}
