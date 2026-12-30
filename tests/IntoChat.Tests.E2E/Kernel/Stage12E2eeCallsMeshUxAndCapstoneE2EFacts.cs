using System.Text;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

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
            await using var mcp1 = await CreateMcpClientAsync(kernel1, ct);

            // 1. Verify Calls v1.7 E2EE SFrame UX & rotate epoch + switch transport
            var callsInitial = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct);
            Assert.Contains("btn:sframe-verified", callsInitial, StringComparison.Ordinal);
            Assert.Contains("End-to-End SFrame Verification", callsInitial, StringComparison.Ordinal);
            Assert.Contains("Direct Voice", callsInitial, StringComparison.Ordinal);

            await PostScreenActAsync(kernel1, "calls", ".", "calls.screen.toggle-sframe", "{}", ct);
            await PostScreenActAsync(kernel1, "calls", ".", "calls.screen.rotate-sframe", "{}", ct);
            await PostScreenActAsync(kernel1, "calls", ".", "calls.screen.switch-transport", """{"mode":"livekit_sframe"}""", ct);

            var callsAfter = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct);
            Assert.Contains("SFU Zero-Knowledge", callsAfter, StringComparison.Ordinal);
            Assert.Contains("#2", callsAfter, StringComparison.Ordinal);

            // 2. Verify Mesh v1.7 pairing, Direct P2P (QUIC), SAS shield, and LAN model sharing
            var meshInitial = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct);
            Assert.Contains("SAS Verified", meshInitial, StringComparison.Ordinal);
            Assert.Contains("LAN P2P AI Model Sharing", meshInitial, StringComparison.Ordinal);

            await PostScreenActAsync(kernel1, "mesh", ".", "mesh.ui.confirm-pair", """{"name":"Field Laptop"}""", ct);
            var meshPaired = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct);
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
            await using var mcp2 = await CreateMcpClientAsync(kernel2, ct);

            var callsRestored = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct);
            Assert.Contains("SFU Zero-Knowledge", callsRestored, StringComparison.Ordinal);
            Assert.Contains("#2", callsRestored, StringComparison.Ordinal);

            var meshRestored = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct);
            Assert.Contains("Field Laptop", meshRestored, StringComparison.Ordinal);

            // Instant 1-click Revoke Device rotates OpenMLS epoch
            await PostScreenActAsync(kernel2, "mesh", ".", "mesh.ui.revoke-device", """{"deviceId":"dev-2"}""", ct);
            var meshRevoked = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct);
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
            Assert.Skip("Windows desktop screenshot E2E test requires Windows.");
            throw new PlatformNotSupportedException("Windows desktop screenshot E2E test requires Windows.");
        }

        var ct = TestContext.Current.CancellationToken;
        var outDir = Environment.GetEnvironmentVariable("INTOCHAT_STAGE12_SCREENSHOT_DIR");
        var isTemp = string.IsNullOrWhiteSpace(outDir);
        var screenshotDir = isTemp
            ? Path.Combine(Path.GetTempPath(), $"intochat-stage12-shots-{Guid.NewGuid():N}")
            : Path.GetFullPath(outDir!);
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
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            otlp.Reset();

            await using var desktop = new WindowsDesktopShellHarness();

            foreach (var mode in new[] { "light", "dark" })
            {
                await PostScreenActAsync(kernel, "settings", ".", "settings.select-pane", """{"pane":"appearance"}""", ct);
                await PostScreenActAsync(kernel, "settings", "appearance", "settings.appearance.set-theme", $$"""{"value":"{{mode}}"}""", ct);

                foreach (var app in new[] { "mesh", "calls" })
                {
                    var proc = desktop.StartWindow(exePath, kernel, windowApp: app);
                    var shot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                        proc,
                        Path.Combine(screenshotDir, $"win-stage12-{app}-{mode}.png"),
                        TimeSpan.FromSeconds(30),
                        ct);
                    Assert.True(shot.Width >= 400 && shot.Height >= 300 && shot.DistinctColors > 8);
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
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

    private static Task<McpClient> CreateMcpClientAsync(KernelProcessHarness kernel, CancellationToken ct)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private static async Task<string> CallToolAsync(
        McpClient client,
        string name,
        IReadOnlyDictionary<string, object?> args,
        CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, args, cancellationToken: ct);
        var text = string.Join(
            Environment.NewLine,
            result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        return text;
    }

    private static async Task PostScreenActAsync(
        KernelProcessHarness kernel,
        string appId,
        string target,
        string signal,
        string argsJson,
        CancellationToken ct)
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
}
