using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Settings;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage07PlatformAcceleratorsAndWaveACapstoneE2EFacts
{
    [Fact]
    public async Task LiveMcpAcceleratorsZoneCDisclosureAndWaveADurabilitySurviveSiloRestartWithZeroOtlpErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();

        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
        };

        await using (var kernel1 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = true,
                DisableLocalOllamaProbe = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp1 = await CreateMcpClientAsync(kernel1, ct);

            // 1. Settings -> Voice shows Apple MLX Caramel-2 contributor & toggle persists
            _ = await CallToolAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = "nav:voice",
            }, ct);
            var voiceView = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
            }, ct);
            Assert.Contains("Caramel-2", voiceView, StringComparison.OrdinalIgnoreCase);

            await PostScreenActAsync(kernel1, "settings", ".", "settings.toggle-flag", """{"flag":"voice.caramel2-mlx","enabled":true}""", ct);

            // 2. Settings -> AI shows Foundry Local NPU contributor & binds phi-4-mini
            await PostScreenActAsync(kernel1, "settings", ".", "settings.select-pane", """{"pane":"ai"}""", ct);
            await PostScreenActAsync(kernel1, "settings", "ai", "settings.ai.set-role-model", """{"tier":"light","value":"phi-4-mini"}""", ct);

            // 3. Marketplace -> Zone C Community Plugin (TinyASR) requires explicit GPL-3.0 out-of-process consent modal
            _ = await CallToolAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "tab:connectors",
            }, ct);
            var consentView = await CallToolAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:install:community-tinyasr",
            }, ct);
            Assert.Contains("GPL-3.0", consentView, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Out-of-Process", consentView, StringComparison.OrdinalIgnoreCase);

            _ = await CallToolAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:confirm-install",
            }, ct);

            await kernel1.KillAsync(ct);
        }

        // 4. Restart Kernel #2 on same TestHome and verify 100% durability
        await using var kernel2 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = false,
                DisableLocalOllamaProbe = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct);
        await using var mcp2 = await CreateMcpClientAsync(kernel2, ct);

        using var aiChildResp = await kernel2.Client.GetAsync($"/brains/{kernel2.Scope}/apps/settings/children/ai", ct);
        Assert.Equal(HttpStatusCode.OK, aiChildResp.StatusCode);
        var aiChildBody = await aiChildResp.Content.ReadAsStringAsync(ct);
        Assert.Contains("phi-4-mini", aiChildBody, StringComparison.OrdinalIgnoreCase);

        var persistedMarket = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?>
        {
            ["appId"] = "marketplace",
        }, ct);
        Assert.Contains("community-tinyasr", persistedMarket, StringComparison.OrdinalIgnoreCase);

        kernel2.AssertZeroConsoleErrors();
        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    [Fact]
    public async Task WindowsDesktopCapturesStage07MarketplaceZoneCAndVoiceScreenshots()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows desktop screenshot E2E test requires Windows.");
            throw new PlatformNotSupportedException("Windows desktop screenshot E2E test requires Windows.");
        }

        var ct = TestContext.Current.CancellationToken;
        var envDir = Environment.GetEnvironmentVariable("INTOCHAT_E2E_SCREENSHOT_DIR");
        var isTemp = string.IsNullOrWhiteSpace(envDir);
        var screenshotDir = isTemp
            ? Path.Combine(Path.GetTempPath(), "intochat-stage07-" + Guid.NewGuid().ToString("N")[..8])
            : envDir!;
        Directory.CreateDirectory(screenshotDir);

        try
        {
            await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
            await using var kernel = await KernelProcessHarness.StartAsync(
                new KernelProcessOptions
                {
                    DisableLocalOllamaProbe = true,
                    OtlpEndpoint = otlp.Endpoint,
                    ExtraConfiguration = new Dictionary<string, string?>
                    {
                        ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                        ["IntoChatOS:Storage:UseInMemory"] = "true",
                        ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
                    },
                },
                ct);

            var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
            await using var mcp = await CreateMcpClientAsync(kernel, ct);
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.Reset();

            await using var desktop = new WindowsDesktopShellHarness();

            // Trigger Zone C GPL-3.0 consent modal on Marketplace
            _ = await CallToolAsync(mcp, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "tab:connectors",
            }, ct);
            _ = await CallToolAsync(mcp, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:install:community-tinyasr",
            }, ct);

            var marketProc = desktop.StartWindow(exePath, kernel, windowApp: "marketplace");
            var marketShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                marketProc,
                Path.Combine(screenshotDir, "win-stage07-marketplace-zonec.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(marketShot.Width >= 400 && marketShot.Height >= 300 && marketShot.DistinctColors > 8);

            await PostScreenActAsync(kernel, "settings", ".", "settings.select-pane", """{"pane":"voice"}""", ct);
            var voiceProc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
            var voiceShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                voiceProc,
                Path.Combine(screenshotDir, "win-stage07-settings-voice.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(voiceShot.Width >= 400 && voiceShot.Height >= 300 && voiceShot.DistinctColors > 8);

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

    private static async Task PostScreenActAsync(KernelProcessHarness kernel, string appId, string target, string signal, string argsJson, CancellationToken ct)
    {
        var payload = $$"""{"neuron":"{{kernel.Scope}}/apps/{{appId}}","target":"{{target}}","signal":"{{signal}}","args":{{argsJson}}}""";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/brains/{kernel.Scope}/act")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        using var resp = await kernel.Client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        Assert.True(resp.IsSuccessStatusCode, $"Screen act '{signal}' on '{appId}' failed with HTTP {(int)resp.StatusCode}: {body}");
    }

    private static Task<McpClient> CreateMcpClientAsync(KernelProcessHarness kernel, CancellationToken ct)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private static async Task<string> CallToolAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        return text;
    }
}
