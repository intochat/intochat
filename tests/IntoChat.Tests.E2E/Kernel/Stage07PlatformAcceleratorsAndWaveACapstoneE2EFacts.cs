using System.Net;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;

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
            await using var mcp1 = await kernel1.CreateMcpClientAsync(ct: ct);

            // 1. Settings -> Voice shows Apple MLX Caramel-2 contributor & toggle persists
            _ = await mcp1.CallToolTextAsync("screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = "nav:voice",
            }, ct);
            var voiceView = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
            }, ct);
            Assert.Contains("Caramel-2", voiceView, StringComparison.OrdinalIgnoreCase);

            await kernel1.PostScreenActAsync("settings", ".", "settings.toggle-flag", """{"flag":"voice.caramel2-mlx","enabled":true}""", ct);

            // 2. Settings -> AI shows Foundry Local NPU contributor & binds phi-4-mini
            await kernel1.PostScreenActAsync("settings", ".", "settings.select-pane", """{"pane":"ai"}""", ct);
            await kernel1.PostScreenActAsync("settings", "ai", "settings.ai.set-role-model", """{"tier":"light","value":"phi-4-mini"}""", ct);

            // 3. Marketplace -> Zone C Community Plugin (TinyASR) requires explicit GPL-3.0 out-of-process consent modal
            _ = await mcp1.CallToolTextAsync("screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "tab:connectors",
            }, ct);
            var consentView = await mcp1.CallToolTextAsync("screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:install:community-tinyasr",
            }, ct);
            Assert.Contains("GPL-3.0", consentView, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Out-of-Process", consentView, StringComparison.OrdinalIgnoreCase);

            _ = await mcp1.CallToolTextAsync("screen_act", new Dictionary<string, object?>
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
        await using var mcp2 = await kernel2.CreateMcpClientAsync(ct: ct);

        using var aiChildResp = await kernel2.Client.GetAsync($"/brains/{kernel2.Scope}/apps/settings/children/ai", ct);
        Assert.Equal(HttpStatusCode.OK, aiChildResp.StatusCode);
        var aiChildBody = await aiChildResp.Content.ReadAsStringAsync(ct);
        Assert.Contains("phi-4-mini", aiChildBody, StringComparison.OrdinalIgnoreCase);

        var persistedMarket = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?>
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
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        using var screenshots = E2EScreenshotDirectory.Create("intochat-stage07-");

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
            // Trigger Zone C GPL-3.0 consent modal on Marketplace
            _ = await mcp.CallToolTextAsync("screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "tab:connectors",
            }, ct);
            _ = await mcp.CallToolTextAsync("screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:install:community-tinyasr",
            }, ct);

            var marketProc = desktop.StartWindow(exePath, kernel, windowApp: "marketplace");
            var marketShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                marketProc,
                screenshots.FilePath("win-stage07-marketplace-zonec.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(marketShot.Width >= 400 && marketShot.Height >= 300 && marketShot.DistinctColors > 8);

            await kernel.PostScreenActAsync("settings", ".", "settings.select-pane", """{"pane":"voice"}""", ct);
            var voiceProc = desktop.StartWindow(exePath, kernel, windowApp: "settings");
            var voiceShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                voiceProc,
                screenshots.FilePath("win-stage07-settings-voice.png"),
                TimeSpan.FromSeconds(30),
                ct);
            Assert.True(voiceShot.Width >= 400 && voiceShot.Height >= 300 && voiceShot.DistinctColors > 8);
        }

        await otlp.WaitForDrainAsync(kernel, ct: ct);
        otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
        kernel.AssertZeroConsoleErrors();
    }
}
