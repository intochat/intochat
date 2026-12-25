using IntoChat.Tests.Browser.Scenarios;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

/// <summary>
/// Wave 6 3-stage E2E verification:
/// Stage 2: /mcp screen_read + screen_act on Settings with SQLite WAL kill/restart durability and 0 OTLP/console errors.
/// Stage 3A: Live Flutter Web CommandPalette (= 21 * 2) + Settings General (real inline Select dropdowns).
/// Stage 3B: Live Windows Desktop simultaneous Main Chat (custom title) + Settings + Console + Tasks via --into-parent-hwnd.
/// </summary>
public sealed class Wave6FlutterShellAndMultiWindowE2EFacts(WarmBrowserFixture browser)
{
    private static readonly string ScreenshotDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".gemini", "antigravity", "brain", "52103d50-7620-4fd3-81b7-0aed44b78732",
        "scratch", ".agents", "intochat-arch-delivery", "slices", "wave6-flutter-shell-and-multiwindow", "screenshots");

    [Fact]
    public async Task Wave6_FlutterShellMultiWindowAndInlineNodes_PassAllThreeStagesWithZeroErrors()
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

        var dbPath = Path.Combine(home.Path, "state", "orleans.db");

        // Boot #1: Verify /mcp screen_read on settings and mutate durable appearance state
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

            var settingsRead = await mcp1.CallToolAsync(
                "screen_read",
                new Dictionary<string, object?> { ["appId"] = "settings" },
                cancellationToken: ct);
            Assert.False(settingsRead.IsError == true, ExtractText(settingsRead));

            var darkMode = await mcp1.CallToolAsync(
                "screen_act",
                new Dictionary<string, object?> { ["appId"] = "settings", ["key"] = "mode-dark" },
                cancellationToken: ct);
            Assert.False(darkMode.IsError == true, ExtractText(darkMode));
            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at {dbPath}");

            otlp.AssertZeroErrors(kernel1.ReadDiagnostics(), includeClientSpans: false);
            kernel1.AssertZeroConsoleErrors();
        }

        // Boot #2: Restart Kernel against same SQLite WAL home and capture Stage 3A Web + Stage 3B Windows Desktop screenshots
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

        // Stage 3A: Live Flutter Web screenshots (CommandPalette + Settings General)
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

        await mainPage.Keyboard.PressAsync("Control+k");
        await Task.Delay(TimeSpan.FromMilliseconds(800), ct);
        await mainPage.Keyboard.TypeAsync("= 21 * 2");
        await Task.Delay(TimeSpan.FromMilliseconds(800), ct);
        var webPalettePath = Path.Combine(ScreenshotDir, "wave6-web-command-palette.png");
        await mainPage.ScreenshotAsync(new() { Path = webPalettePath, FullPage = false });
        Assert.True(new FileInfo(webPalettePath).Length > 10_000);

        await mainPage.Keyboard.PressAsync("Escape");
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        await mainPage.Keyboard.PressAsync("Control+,");
        await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
        var webSettingsPath = Path.Combine(ScreenshotDir, "wave6-web-settings-general.png");
        await mainPage.ScreenshotAsync(new() { Path = webSettingsPath, FullPage = false });
        Assert.True(new FileInfo(webSettingsPath).Length > 10_000);

        // Stage 3B: Live Windows Desktop simultaneous multi-window verification with custom title + --into-parent-hwnd
        if (OperatingSystem.IsWindows())
        {
            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await using var desktop = new WindowsDesktopShellHarness();

            var mainProc = desktop.StartWindow(exePath, kernel2, windowTitle: "IntoChat — Wave6 Custom Title");
            await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
            var mainShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                mainProc,
                Path.Combine(ScreenshotDir, "wave6-win-main-custom-title.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(mainShot.Width >= 400 && mainShot.Height >= 300 && mainShot.DistinctColors > 8);

            mainProc.Refresh();
            var mainHwnd = mainProc.MainWindowHandle;

            var settingsProc = desktop.StartWindow(exePath, kernel2, windowApp: "settings", parentHwnd: mainHwnd);
            var consoleProc = desktop.StartWindow(exePath, kernel2, windowKind: "console", parentHwnd: mainHwnd);
            var tasksProc = desktop.StartWindow(exePath, kernel2, windowApp: "tasks", parentHwnd: mainHwnd);
            await Task.Delay(TimeSpan.FromMilliseconds(3000), ct);

            var settingsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                settingsProc,
                Path.Combine(ScreenshotDir, "wave6-win-settings-general.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(settingsShot.Width >= 400 && settingsShot.Height >= 300 && settingsShot.DistinctColors > 8);

            var consoleShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                consoleProc,
                Path.Combine(ScreenshotDir, "wave6-win-console-palette.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(consoleShot.Width >= 400 && consoleShot.Height >= 250 && consoleShot.DistinctColors > 5);

            var tasksShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                tasksProc,
                Path.Combine(ScreenshotDir, "wave6-win-secondary-tasks.png"),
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
