using System.Net;
using System.Text;
using IntoChat.Sdk.Settings;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;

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
            await using var mcp1 = await kernel1.CreateMcpClientAsync(ct: ct);

            // 1. Open Settings -> AI & Providers, set RoutingProfile = local-first, bind Medium = qwen3:8b
            await kernel1.PostScreenActAsync("settings", ".", "settings.select-pane", """{"pane":"ai"}""", ct);
            await kernel1.PostScreenActAsync("settings", "ai", "settings.ai.set-routing-profile", """{"value":"local-first"}""", ct);
            await kernel1.PostScreenActAsync("settings", "ai", "settings.ai.set-role-model", """{"tier":"medium","value":"qwen3:8b"}""", ct);

            // 2. Switch to Voice & Calls via MCP screen_act, set STT/TTS and run latency probe
            var settingsBefore = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
            }, ct);
            Assert.Contains("nav:voice", settingsBefore, StringComparison.Ordinal);
            _ = await mcp1.CallToolTextAsync("screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = "nav:voice",
            }, ct);
            await kernel1.PostScreenActAsync("settings", ".", "settings.voice.set-stt", """{"value":"parakeet-tdt-0.6b-v3"}""", ct);
            await kernel1.PostScreenActAsync("settings", ".", "settings.voice.set-tts", """{"value":"kokoro-82m"}""", ct);
            await kernel1.PostScreenActAsync("settings", ".", "settings.voice.test-latency", "{}", ct);

            var voiceView = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?>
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

        await using var mcp2 = await kernel2.CreateMcpClientAsync(ct: ct);

        var persistedVoice = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?>
        {
            ["appId"] = "settings",
        }, ct);
        Assert.Contains("parakeet-tdt-0.6b-v3", persistedVoice, StringComparison.Ordinal);
        Assert.Contains("kokoro-82m", persistedVoice, StringComparison.Ordinal);

        _ = await mcp2.CallToolTextAsync("screen_act", new Dictionary<string, object?>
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
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        using var screenshots = E2EScreenshotDirectory.Create("intochat-stage06-");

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
        await using (var mcp = await kernel.CreateMcpClientAsync(ct: ct))
        await using (var desktop = new WindowsDesktopShellHarness())
        {
            foreach (var mode in new[] { "light", "dark" })
            {
                _ = await mcp.CallToolTextAsync("neurons_call", new Dictionary<string, object?>
                {
                    ["contract"] = typeof(IUserSettings).FullName,
                    ["key"] = IUserSettings.Key(new BrainId(kernel.Scope)),
                    ["method"] = nameof(IUserSettings.SetPreferences),
                    ["arguments"] = $$"""{"themeMode":"{{mode}}"}""",
                }, ct);

                var chatProc = desktop.StartWindow(exePath, kernel);
                var chatShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    chatProc,
                    screenshots.FilePath($"win-chat-{mode}.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(chatShot.Width >= 400 && chatShot.Height >= 300 && chatShot.DistinctColors > 8);

                await kernel.PostScreenActAsync("settings", ".", "settings.select-pane", """{"pane":"ai"}""", ct);
                var aiProc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
                var aiShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    aiProc,
                    screenshots.FilePath($"win-settings-ai-{mode}.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(aiShot.Width >= 400 && aiShot.Height >= 300 && aiShot.DistinctColors > 8);

                await kernel.PostScreenActAsync("settings", ".", "settings.select-pane", """{"pane":"voice"}""", ct);
                var voiceProc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
                var voiceShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    voiceProc,
                    screenshots.FilePath($"win-settings-voice-{mode}.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(voiceShot.Width >= 400 && voiceShot.Height >= 300 && voiceShot.DistinctColors > 8);
            }
        }

        await otlp.WaitForDrainAsync(kernel, ct: ct);
        otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
        kernel.AssertZeroConsoleErrors();
    }
}
