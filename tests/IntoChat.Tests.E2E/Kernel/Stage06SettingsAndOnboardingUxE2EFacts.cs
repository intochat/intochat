using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Settings;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage06SettingsAndOnboardingUxE2EFacts
{
    [Fact]
    public async Task LiveMcpAiAndVoiceSettingsPersistAcrossSiloRestartWithZeroOtlpErrors()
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

            // 1. Open Settings -> AI & Providers, set RoutingProfile = local-first, bind Medium = qwen3:8b
            await PostScreenActAsync(kernel1, "settings", ".", "settings.select-pane", """{"pane":"ai"}""", ct);
            await PostScreenActAsync(kernel1, "settings", "ai", "settings.ai.set-routing-profile", """{"value":"local-first"}""", ct);
            await PostScreenActAsync(kernel1, "settings", "ai", "settings.ai.set-role-model", """{"tier":"medium","value":"qwen3:8b"}""", ct);

            // 2. Switch to Voice & Calls via MCP screen_act, set STT/TTS and run latency probe
            var settingsBefore = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
            }, ct);
            Assert.Contains("nav:voice", settingsBefore, StringComparison.Ordinal);
            _ = await CallToolAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = "nav:voice",
            }, ct);
            await PostScreenActAsync(kernel1, "settings", ".", "settings.voice.set-stt", """{"value":"parakeet-tdt-0.6b-v3"}""", ct);
            await PostScreenActAsync(kernel1, "settings", ".", "settings.voice.set-tts", """{"value":"kokoro-82m"}""", ct);
            await PostScreenActAsync(kernel1, "settings", ".", "settings.voice.test-latency", "{}", ct);

            var voiceView = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
            }, ct);
            Assert.Contains("0 MB GPU VRAM", voiceView, StringComparison.Ordinal);
            Assert.Contains("ms", voiceView, StringComparison.Ordinal);

            // 3. Exercise Day-0 provisioner HTTP endpoints
            using var transfersResp = await kernel1.Client.GetAsync($"/brains/{kernel1.Scope}/ai/provisioner/transfers", ct);
            Assert.Equal(HttpStatusCode.OK, transfersResp.StatusCode);

            using var thinkingReq = new HttpRequestMessage(HttpMethod.Post, $"/brains/{kernel1.Scope}/ai/provisioner/thinking-toggled")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            using var thinkingResp = await kernel1.Client.SendAsync(thinkingReq, ct);
            Assert.Equal(HttpStatusCode.NoContent, thinkingResp.StatusCode);

            await kernel1.KillAsync(ct);
        }

        // 4. Restart Kernel #2 on the same TestHome and verify 100% persistence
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

        var persistedVoice = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?>
        {
            ["appId"] = "settings",
        }, ct);
        Assert.Contains("parakeet-tdt-0.6b-v3", persistedVoice, StringComparison.Ordinal);
        Assert.Contains("kokoro-82m", persistedVoice, StringComparison.Ordinal);

        _ = await CallToolAsync(mcp2, "screen_act", new Dictionary<string, object?>
        {
            ["appId"] = "settings",
            ["key"] = "nav:ai",
        }, ct);
        using var aiChildResp = await kernel2.Client.GetAsync($"/brains/{kernel2.Scope}/apps/settings/children/ai", ct);
        Assert.Equal(HttpStatusCode.OK, aiChildResp.StatusCode);
        var aiChildBody = await aiChildResp.Content.ReadAsStringAsync(ct);
        Assert.Contains("local-first", aiChildBody, StringComparison.Ordinal);
        Assert.Contains("qwen3:8b", aiChildBody, StringComparison.Ordinal);
        Assert.Contains("meter:vram", aiChildBody, StringComparison.Ordinal);
        Assert.Contains("row:download:qwen3:8b", aiChildBody, StringComparison.Ordinal);

        kernel2.AssertZeroConsoleErrors();
        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    [Fact]
    public async Task WindowsDesktopCapturesStage06WarmPaperAndWarmInkAiAndVoiceScreenshots()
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
            ? Path.Combine(Path.GetTempPath(), "intochat-stage06-" + Guid.NewGuid().ToString("N")[..8])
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

            foreach (var mode in new[] { "light", "dark" })
            {
                _ = await CallToolAsync(mcp, "neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IUserSettings).FullName,
                    ["key"] = IUserSettings.Key(new BrainId(kernel.Scope)),
                    ["method"] = nameof(IUserSettings.SetPreferences),
                    ["arguments"] = $$"""{"themeMode":"{{mode}}"}""",
                }, ct);

                var chatProc = desktop.StartWindow(exePath, kernel);
                var chatShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    chatProc,
                    Path.Combine(screenshotDir, $"win-chat-{mode}.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(chatShot.Width >= 400 && chatShot.Height >= 300 && chatShot.DistinctColors > 8);

                await PostScreenActAsync(kernel, "settings", ".", "settings.select-pane", """{"pane":"ai"}""", ct);
                var aiProc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
                var aiShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    aiProc,
                    Path.Combine(screenshotDir, $"win-settings-ai-{mode}.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(aiShot.Width >= 400 && aiShot.Height >= 300 && aiShot.DistinctColors > 8);

                await PostScreenActAsync(kernel, "settings", ".", "settings.select-pane", """{"pane":"voice"}""", ct);
                var voiceProc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
                var voiceShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    voiceProc,
                    Path.Combine(screenshotDir, $"win-settings-voice-{mode}.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(voiceShot.Width >= 400 && voiceShot.Height >= 300 && voiceShot.DistinctColors > 8);
            }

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
