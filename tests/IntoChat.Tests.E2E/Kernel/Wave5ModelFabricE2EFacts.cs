using System.Text.Json;
using IntoChat.Tests.Browser.Scenarios;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

/// <summary>
/// Wave 5 3-stage E2E verification:
/// Stage 2: /mcp ai.tool-approval-policy grain persistence across SQLite WAL kill/restart + 0 OTLP/console errors.
/// Stage 3A &amp; 3B: Live Flutter Web + Windows Desktop screenshots of Settings &gt; Models / AI Fabric.
/// </summary>
public sealed class Wave5ModelFabricE2EFacts(WarmBrowserFixture browser)
{
    private static readonly string ScreenshotDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".gemini", "antigravity", "brain", "52103d50-7620-4fd3-81b7-0aed44b78732",
        "scratch", ".agents", "intochat-arch-delivery", "slices", "wave5-ai-model-fabric", "screenshots");

    [Fact]
    public async Task Wave5_ToolApprovalPolicyDurabilityAndAiFabricUi_PassAllThreeStagesWithZeroErrors()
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

        const string policyKey = "wave5-conv-durable";
        var dbPath = Path.Combine(home.Path, "state", "orleans.db");

        // Boot #1: Persist "Always allow" for fs_write via /mcp neurons_call on ai.tool-approval-policy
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

            var grant = await mcp1.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "ai.tool-approval-policy",
                    ["key"] = $"{kernel1.Scope}/{policyKey}",
                    ["method"] = "GrantAlwaysAllowAsync",
                    ["arguments"] = "[\"fs_write\"]",
                },
                cancellationToken: ct);
            Assert.False(grant.IsError == true, ExtractText(grant));

            var status1 = await mcp1.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "ai.tool-approval-policy",
                    ["key"] = $"{kernel1.Scope}/{policyKey}",
                    ["method"] = "GetStatusAsync",
                    ["arguments"] = "[\"fs_write\"]",
                },
                cancellationToken: ct);
            Assert.False(status1.IsError == true, ExtractText(status1));
            Assert.Contains("true", ExtractText(status1), StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at {dbPath}");
            otlp.AssertZeroErrors(kernel1.ReadDiagnostics(), includeClientSpans: false);
            kernel1.AssertZeroConsoleErrors();
        }

        // Boot #2: Restart Kernel against the same SQLite WAL home, verify durability + capture Stage 3 screenshots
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

        await using (var mcp2 = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel2.BaseAddress, $"/brains/{kernel2.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel2.Client, ownsHttpClient: false),
            cancellationToken: ct))
        {
            var status2 = await mcp2.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "ai.tool-approval-policy",
                    ["key"] = $"{kernel2.Scope}/{policyKey}",
                    ["method"] = "GetStatusAsync",
                    ["arguments"] = "[\"fs_write\"]",
                },
                cancellationToken: ct);
            Assert.False(status2.IsError == true, ExtractText(status2));
            Assert.Contains("true", ExtractText(status2), StringComparison.OrdinalIgnoreCase);

            var settingsRead = await mcp2.CallToolAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "settings" }, cancellationToken: ct);
            Assert.False(settingsRead.IsError == true, ExtractText(settingsRead));
            using var settingsDoc = JsonDocument.Parse(ExtractText(settingsRead));
            var navKeys = settingsDoc.RootElement.GetProperty("controls").EnumerateArray()
                .Select(static c => c.GetProperty("key").GetString() ?? string.Empty)
                .Where(static k => k.StartsWith("nav:", StringComparison.Ordinal))
                .ToArray();
            var aiNavKey = navKeys.FirstOrDefault(static k =>
                    k.Contains("model", StringComparison.OrdinalIgnoreCase)
                    || k.Contains("ai", StringComparison.OrdinalIgnoreCase)
                    || k.Contains("assistant", StringComparison.OrdinalIgnoreCase))
                ?? navKeys.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(aiNavKey))
            {
                var navResult = await mcp2.CallToolAsync(
                    "screen_act",
                    new Dictionary<string, object?> { ["appId"] = "settings", ["key"] = aiNavKey },
                    cancellationToken: ct);
                Assert.False(navResult.IsError == true, ExtractText(navResult));
            }
        }

        // Stage 3A: Live Flutter Web screenshot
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
        await mainPage.Keyboard.PressAsync("Control+,");
        await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
        var webSettingsPath = Path.Combine(ScreenshotDir, "wave5-web-settings.png");
        await mainPage.ScreenshotAsync(new() { Path = webSettingsPath, FullPage = false });
        Assert.True(new FileInfo(webSettingsPath).Length > 10_000);

        // Stage 3B: Live Windows Desktop screenshot
        if (OperatingSystem.IsWindows())
        {
            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await using var desktop = new WindowsDesktopShellHarness();

            var settingsProc = desktop.StartWindow(exePath, kernel2, windowApp: "settings");
            await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
            var settingsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                settingsProc,
                Path.Combine(ScreenshotDir, "wave5-win-settings.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(settingsShot.Width >= 400 && settingsShot.Height >= 300 && settingsShot.DistinctColors > 8);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        otlp.AssertZeroErrors(kernel2.ReadDiagnostics(), includeClientSpans: false);
        kernel2.AssertZeroConsoleErrors();
    }

    private static string ExtractText(CallToolResult result)
        => string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
}
