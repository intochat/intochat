using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage12E2eeCallsMeshUxAndCapstoneE2EFacts
{
    [Fact]
    public async Task LiveKernelCallsAndMeshSurviveSiloKillRestartWithZeroOtlpErrors()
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

            // 1. Verify Calls v1.7 E2EE SFrame UX & rotate epoch + switch transport
            var callsInitial = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct);
            Assert.Contains("btn:sframe-verified", callsInitial, StringComparison.Ordinal);
            Assert.Contains("End-to-End SFrame Verification", callsInitial, StringComparison.Ordinal);
            Assert.Contains("Direct Voice", callsInitial, StringComparison.Ordinal);

            await kernel1.PostScreenActAsync("calls", ".", "calls.screen.toggle-sframe", "{}", ct);
            await kernel1.PostScreenActAsync("calls", ".", "calls.screen.rotate-sframe", "{}", ct);
            await kernel1.PostScreenActAsync("calls", ".", "calls.screen.switch-transport", """{"mode":"livekit_sframe"}""", ct);

            var callsAfter = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct);
            Assert.Contains("SFU Zero-Knowledge", callsAfter, StringComparison.Ordinal);
            Assert.Contains("#2", callsAfter, StringComparison.Ordinal);

            // 2. Verify Mesh v1.7 pairing, Direct P2P (QUIC), SAS shield, and LAN model sharing
            var meshInitial = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct);
            Assert.Contains("SAS Verified", meshInitial, StringComparison.Ordinal);
            Assert.Contains("LAN P2P AI Model Sharing", meshInitial, StringComparison.Ordinal);

            await kernel1.PostScreenActAsync("mesh", ".", "mesh.ui.confirm-pair", """{"name":"Field Laptop"}""", ct);
            var meshPaired = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct);
            Assert.Contains("Field Laptop", meshPaired, StringComparison.Ordinal);
            Assert.Contains("Direct P2P (QUIC)", meshPaired, StringComparison.Ordinal);
            Assert.Contains("Revoke Device", meshPaired, StringComparison.Ordinal);

            // Hard kill silo
            await kernel1.KillAsync(ct);
        }

        // Restart Kernel on the same durable TestHome
        await using (var kernel2 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = false,
                DisableLocalOllamaProbe = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp2 = await kernel2.CreateMcpClientAsync(ct: ct);

            var callsRestored = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct);
            Assert.Contains("SFU Zero-Knowledge", callsRestored, StringComparison.Ordinal);
            Assert.Contains("#2", callsRestored, StringComparison.Ordinal);

            var meshRestored = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct);
            Assert.Contains("Field Laptop", meshRestored, StringComparison.Ordinal);

            // Instant 1-click Revoke Device rotates OpenMLS epoch
            await kernel2.PostScreenActAsync("mesh", ".", "mesh.ui.revoke-device", """{"deviceId":"dev-2"}""", ct);
            var meshRevoked = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct);
            Assert.DoesNotContain("dev:dev-2", meshRevoked, StringComparison.Ordinal);
            Assert.Contains("Revoked 'Field Laptop'", meshRevoked, StringComparison.Ordinal);
            Assert.Contains("Epoch #3", meshRevoked, StringComparison.Ordinal);

            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    [Fact]
    public async Task WindowsDesktopCapturesStage12WarmPaperAndWarmInkCallsAndMeshScreenshots()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var ct = TestContext.Current.CancellationToken;
        using var screenshots = E2EScreenshotDirectory.Create("intochat-stage12-shots-", envVarName: "INTOCHAT_STAGE12_SCREENSHOT_DIR");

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
        await using (var desktop = new WindowsDesktopShellHarness())
        {
            foreach (var mode in new[] { "light", "dark" })
            {
                await kernel.PostScreenActAsync("settings", ".", "settings.select-pane", """{"pane":"appearance"}""", ct);
                await kernel.PostScreenActAsync("settings", "appearance", "settings.appearance.set-theme", $$"""{"value":"{{mode}}"}""", ct);

                foreach (var app in new[] { "mesh", "calls" })
                {
                    var proc = desktop.StartWindow(exePath, kernel, windowApp: app);
                    var shot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                        proc,
                        screenshots.FilePath($"win-stage12-{app}-{mode}.png"),
                        TimeSpan.FromSeconds(30),
                        ct);
                    Assert.True(shot.Width >= 400 && shot.Height >= 300 && shot.DistinctColors > 8);
                }
            }
        }

        await otlp.WaitForDrainAsync(kernel, ct: ct);
        otlp.AssertZeroErrors(kernel.ReadDiagnostics(), includeClientSpans: false);
        kernel.AssertZeroConsoleErrors();
    }
}
