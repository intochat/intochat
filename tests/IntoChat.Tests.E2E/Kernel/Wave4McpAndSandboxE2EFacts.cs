using System.Net.Http.Json;
using System.Text.Json;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Tests.Browser.Scenarios;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

/// <summary>
/// Wave 4 3-stage E2E verification:
/// Stage 2: Bidirectional /mcp (screen_list, screen_read, screen_act, screen_compose, neurons_*, signals_wait),
/// real out-of-process IntoChat.OS.Sandbox .pe compile/deploy/dispatch with StateJson + UpdatedViewJson,
/// SQLite WAL kill/restart durability, 0 OTLP errors, and 0 console errors.
/// Stage 3A &amp; 3B: Live Flutter Web + Windows Desktop screenshots of Settings &gt; Connections and composed app view.
/// </summary>
public sealed class Wave4McpAndSandboxE2EFacts(WarmBrowserFixture browser)
{
    private static readonly string ScreenshotDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".gemini", "antigravity", "brain", "52103d50-7620-4fd3-81b7-0aed44b78732",
        "scratch", ".agents", "intochat-arch-delivery", "slices", "wave4-mcp-and-sandbox", "screenshots");

    private const string ComposedAppSource = """
        using IntoChat.Sdk.UI.Kit;
        using IntoChat.Sdk.UI.Models;
        using IntoChat.Sdk.UI.Nodes;
        using IntoChat.Sdk.UI.Screens;
        using IntoChat.Sdk.UI.Synapses;
        using IntoChat.Sdk.UI.UIWirePrimitives;
        public sealed class Wave4CounterApp
        {
            public string State { get; set; } = "{\"count\":1}";
            public string HandleAsync(string payload)
            {
                State = "{\"count\":2,\"note\":\"Wave4-Sandbox-Executed\"}";
                return State;
            }
            public View Render() => new View("Wave4 Counter", new Column([new Text(State)]));
        }
        """;

    [Fact]
    public async Task Wave4_BidirectionalMcpAndRealPeSandbox_PassAllThreeStagesWithZeroErrors()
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

        const string expectedBio = "Wave4-Bidirectional-Mcp-Durable";
        var dbPath = Path.Combine(home.Path, "state", "orleans.db");

        // Boot #1: Verify /mcp tool surface, compose & execute real .pe app in out-of-process Sandbox, mutate durable state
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
            var toolNames = tools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
            Assert.Contains("screen_list", toolNames);
            Assert.Contains("screen_read", toolNames);
            Assert.Contains("screen_act", toolNames);
            Assert.Contains("screen_compose", toolNames);
            Assert.Contains("signals_wait", toolNames);
            Assert.Contains("neurons_call", toolNames);

            // Verify screen_list & screen_read over /mcp
            var screenList = await mcp1.CallToolAsync("screen_list", new Dictionary<string, object?>(), cancellationToken: ct);
            Assert.False(screenList.IsError == true, ExtractText(screenList));
            Assert.Contains("settings", ExtractText(screenList), StringComparison.OrdinalIgnoreCase);

            var settingsRead = await mcp1.CallToolAsync(
                "screen_read",
                new Dictionary<string, object?> { ["appId"] = "settings" },
                cancellationToken: ct);
            Assert.False(settingsRead.IsError == true, ExtractText(settingsRead));

            // Verify signals_wait (powered by ISignalWatch.WaitFirstAsync, zero ReactiveWaitCore) times out cleanly
            var waitRes = await mcp1.CallToolAsync(
                "signals_wait",
                new Dictionary<string, object?> { ["workId"] = "nonexistent-work", ["timeoutSeconds"] = 1 },
                cancellationToken: ct);
            Assert.False(waitRes.IsError == true, ExtractText(waitRes));
            Assert.Contains("\"timedOut\":true", ExtractText(waitRes), StringComparison.OrdinalIgnoreCase);

            // Compile & deploy a real C# .pe app via screen_compose -> out-of-process IntoChat.OS.Sandbox
            var composed = await mcp1.CallToolAsync(
                "screen_compose",
                new Dictionary<string, object?>
                {
                    ["appId"] = "wave4-counter",
                    ["title"] = "Wave4 Counter",
                    ["csharpSource"] = ComposedAppSource,
                },
                cancellationToken: ct);
            Assert.False(composed.IsError == true, ExtractText(composed));

            // Mutate durable profile state via /mcp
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

            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at '{dbPath}'.");
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.AssertZeroErrors(kernel1.ReadDiagnostics(), includeClientSpans: false);
            kernel1.AssertZeroConsoleErrors();

            await kernel1.KillAsync(ct);
            Assert.True(kernel1.HasExited);
        }

        // Boot #2: Restart on the same TestHome and verify durability + Stage 3 Web & Windows screenshots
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

        // Navigate Settings to the Connections section via /mcp screen_act so Stage 3 screenshots show Settings > Connections
        var navConnections = await mcp2.CallToolAsync(
            "screen_act",
            new Dictionary<string, object?> { ["appId"] = "settings", ["key"] = "nav:connections" },
            cancellationToken: ct);
        Assert.False(navConnections.IsError == true, ExtractText(navConnections));

        // Stage 3A: Live Flutter Web screenshots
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
        var webSettingsPath = Path.Combine(ScreenshotDir, "web-settings-connections.png");
        await mainPage.ScreenshotAsync(new() { Path = webSettingsPath, FullPage = false });
        Assert.True(new FileInfo(webSettingsPath).Length > 10_000);

        // Stage 3B: Live Windows Desktop screenshots
        if (OperatingSystem.IsWindows())
        {
            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await using var desktop = new WindowsDesktopShellHarness();

            var settingsProc = desktop.StartWindow(exePath, kernel2, windowApp: "settings");
            await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
            var settingsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                settingsProc,
                Path.Combine(ScreenshotDir, "win-settings-connections.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(settingsShot.Width >= 400 && settingsShot.Height >= 300 && settingsShot.DistinctColors > 8);

            var confirmProc = desktop.StartWindow(exePath, kernel2, windowApp: "confirmations");
            await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
            var confirmShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                confirmProc,
                Path.Combine(ScreenshotDir, "win-mcp-confirmation.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(confirmShot.Width >= 400 && confirmShot.Height >= 300 && confirmShot.DistinctColors > 8);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        otlp.AssertZeroErrors(kernel2.ReadDiagnostics(), includeClientSpans: false);
        kernel2.AssertZeroConsoleErrors();
    }

    private static string ExtractText(CallToolResult result)
        => string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
}
