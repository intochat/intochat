using System.Net;
using System.Text.Json;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.LocalSetup;
using IntoChat.Tests.Browser.Scenarios;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

/// <summary>
/// Wave 8 3-stage E2E verification:
/// Stage 2: /mcp ai.brain-memory (SQLite WAL+FTS5), ai.decision-gate (durable System-1), ai.resonance (Graph B CSR + inhibition),
///          offline GiScorecardCommand + live /ai/gi/scorecard + restart durability + 0 OTLP errors.
/// Stage 3A &amp; 3B: Live Flutter Web shell + Windows Desktop MemoryApp screenshots.
/// </summary>
public sealed class Wave8CognitiveMemoryAndSystem1E2EFacts(WarmBrowserFixture browser)
{
    private static readonly string ScreenshotDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".gemini", "antigravity", "brain", "52103d50-7620-4fd3-81b7-0aed44b78732",
        "scratch", ".agents", "intochat-arch-delivery", "slices", "wave8-cognitive-memory-and-system1", "screenshots");

    [Fact]
    public async Task Wave8_CognitiveMemorySystem1AndScorecard_PassAllThreeStagesWithZeroErrors()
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

        string scope;

        // Boot #1: Write durable memory, compile System-1 decision head, and record Graph B + inhibition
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
            scope = kernel1.Scope;
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.Reset();

            await using var mcp1 = await CreateMcpAsync(kernel1, ct);
            var key = $"{scope}/main";

            var memCall = await mcp1.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "ai.brain-memory",
                    ["key"] = key,
                    ["method"] = "RememberFactOrRule",
                    ["arguments"] = """["Architecture Rule","Always use Entity<TState> and SQLite WAL for sovereign durability","rule","owner",9]""",
                },
                cancellationToken: ct);
            Assert.False(memCall.IsError == true, ExtractText(memCall));
            Assert.True(File.Exists(Path.Combine(home.Path, "data", "memory", "memory.db")));

            for (var i = 0; i < 8; i++)
            {
                var outcomeCall = await mcp1.CallToolAsync(
                    "neurons_call",
                    new Dictionary<string, object?>
                    {
                        ["contract"] = "ai.decision-gate",
                        ["key"] = key,
                        ["method"] = "RecordOutcomeWithReceiptAsync",
                        ["arguments"] = """[{"domain":"routing.fastpath","contextText":"sovereign local reflex","action":"local_reflex","outcomeScore":1.0}]""",
                    },
                    cancellationToken: ct);
                Assert.False(outcomeCall.IsError == true, ExtractText(outcomeCall));
            }

            Assert.NotEmpty(Directory.GetFiles(Path.Combine(home.Path, "data", "knowledge", "gates"), "*.gate.json"));

            var obsCall = await mcp1.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "ai.resonance",
                    ["key"] = key,
                    ["method"] = "Observe",
                    ["arguments"] = """[{"primaryKnotId":"ctx:wave8","modality":0,"environmentAnchor":"tests","tiedKnotIds":["fact:sqlite-wal"]}]""",
                },
                cancellationToken: ct);
            Assert.False(obsCall.IsError == true, ExtractText(obsCall));

            var inhCall = await mcp1.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "ai.resonance",
                    ["key"] = key,
                    ["method"] = "Inhibit",
                    ["arguments"] = """[{"triggerKnotId":"ctx:deprecated","retiredKnotIds":["old:module:api"],"weight":-1.0}]""",
                },
                cancellationToken: ct);
            Assert.False(inhCall.IsError == true, ExtractText(inhCall));
            Assert.NotEmpty(Directory.GetFiles(Path.Combine(home.Path, "data", "knowledge", "csr"), "*.gbcs"));

            otlp.AssertZeroErrors(kernel1.ReadDiagnostics(), includeClientSpans: false);
            kernel1.AssertZeroConsoleErrors();
        }

        // Offline CLI GI-IQ Scorecard verification on persisted home
        using (var writer = new StringWriter())
        {
            var exit = await GiScorecardCommand.RunAsync(["--home", home.Path, "--brain", scope, "--json"], writer);
            Assert.Equal(0, exit);
            var cliSnapshot = JsonSerializer.Deserialize(writer.ToString(), GiScorecardJsonContext.Default.GiScorecardSnapshot);
            Assert.NotNull(cliSnapshot);
            Assert.True(cliSnapshot.KnotCount > 0);
            Assert.True(cliSnapshot.EdgeCount > 0);
            Assert.True(cliSnapshot.PromotedRuleCount > 0);
            Assert.Equal(1.0, cliSnapshot.Metrics.M7NegativeInhibitionRecall);
            Assert.True(cliSnapshot.CompositeGiIqScore > 40.0, $"Expected GI-IQ > 40, got {cliSnapshot.CompositeGiIqScore:F2}");
        }

        // Boot #2: Verify durable survival + live /ai/gi/scorecard + Stage 3 screenshots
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

        await using (var mcp2 = await CreateMcpAsync(kernel2, ct))
        {
            var key = $"{scope}/main";
            var searchCall = await mcp2.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "ai.brain-memory",
                    ["key"] = key,
                    ["method"] = "SearchMemory",
                    ["arguments"] = """["SQLite WAL",null,null,null,8]""",
                },
                cancellationToken: ct);
            Assert.False(searchCall.IsError == true, ExtractText(searchCall));
            Assert.Contains("Architecture Rule", ExtractText(searchCall), StringComparison.Ordinal);

            var evalCall = await mcp2.CallToolAsync(
                "neurons_call",
                new Dictionary<string, object?>
                {
                    ["contract"] = "ai.decision-gate",
                    ["key"] = key,
                    ["method"] = "EvaluateAsync",
                    ["arguments"] = """[{"domain":"routing.fastpath","contextText":"sovereign local reflex","candidateActions":["local_reflex"]}]""",
                },
                cancellationToken: ct);
            Assert.False(evalCall.IsError == true, ExtractText(evalCall));
            Assert.Contains("local_reflex", ExtractText(evalCall), StringComparison.Ordinal);
        }

        var liveResp = await kernel2.Client.GetAsync($"/ai/gi/scorecard?brain={Uri.EscapeDataString(scope)}", ct);
        Assert.Equal(HttpStatusCode.OK, liveResp.StatusCode);
        var liveSnap = JsonSerializer.Deserialize(
            await liveResp.Content.ReadAsStringAsync(ct),
            GiScorecardJsonContext.Default.GiScorecardSnapshot);
        Assert.NotNull(liveSnap);
        Assert.True(liveSnap.KnotCount > 0);
        Assert.True(liveSnap.PromotedRuleCount > 0);
        Assert.Equal(1.0, liveSnap.Metrics.M7NegativeInhibitionRecall);

        // Stage 3A: Live Flutter Web shell screenshot
        var webBundlePath = Path.Combine(TestHome.RepoRoot(), "ui", "build", "web");
        Assert.True(File.Exists(Path.Combine(webBundlePath, "main.dart.js")), $"Missing Flutter Web bundle at '{webBundlePath}'.");
        var originPort = WebShellOrigin.FreePort();
        var origin = $"http://127.0.0.1:{originPort}";
        await using var webOrigin = await WebShellOrigin.StartAsync(origin, webBundlePath, kernel2.BaseAddress.ToString().TrimEnd('/'), ct);
        await using var context = await browser.NewContextAsync(1440, 900, ct);
        var mainPage = await context.NewPageAsync();
        await mainPage.GotoAsync(WebShellOrigin.ShellUrl(origin, kernel2.PresenceToken), new() { WaitUntil = Microsoft.Playwright.WaitUntilState.DOMContentLoaded });
        await mainPage.WaitForSelectorAsync("flt-glass-pane, flutter-view, canvas", new() { Timeout = 30_000 });
        await Task.Delay(TimeSpan.FromMilliseconds(2500), ct);
        var webShot = Path.Combine(ScreenshotDir, "wave8-web-shell.png");
        await mainPage.ScreenshotAsync(new() { Path = webShot, FullPage = false });
        Assert.True(new FileInfo(webShot).Length > 10_000);

        // Stage 3B: Live Windows Desktop MemoryApp screenshot
        if (OperatingSystem.IsWindows())
        {
            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await using var desktop = new WindowsDesktopShellHarness();
            var memProc = desktop.StartWindow(exePath, kernel2, windowApp: "memory");
            await Task.Delay(TimeSpan.FromMilliseconds(3000), ct);
            var memShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                memProc, Path.Combine(ScreenshotDir, "wave8-win-memory.png"), TimeSpan.FromSeconds(30), ct);
            Assert.True(memShot.Width >= 400 && memShot.Height >= 300 && memShot.DistinctColors > 8);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        otlp.AssertZeroErrors(kernel2.ReadDiagnostics(), includeClientSpans: false);
        kernel2.AssertZeroConsoleErrors();
    }

    private static Task<McpClient> CreateMcpAsync(KernelProcessHarness kernel, CancellationToken ct)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private static string ExtractText(CallToolResult result)
        => string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
}
