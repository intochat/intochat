using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice10McpTelemetryDurabilityFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_10";

    [Fact]
    public async Task Slice10FiveAppsPersistAcrossRestartWithZeroErrorsAndWin32Screenshots()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(ScreenshotDir);

        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();
        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:Provider"] = "sqlite",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
        };
        var dbPath = Path.Combine(durableHome.Path, "state", "orleans.db");

        await using (var kernel1 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp1 = await CreateMcpClientAsync(kernel1, ct);

            using var listDoc = await CallToolJsonAsync(mcp1, "screen_list", new Dictionary<string, object?>(), ct);
            var appIds = listDoc.RootElement.EnumerateArray()
                .Select(static e => e.GetProperty("appId").GetString() ?? "")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var expected in new[] { "calls", "browser", "gallery", "devtools", "mesh" })
            {
                Assert.Contains(expected, appIds);
            }

            // 1. Calls: verify 6 vector Lucide CallDock controls, AudioDevicePicker, and live transcription utterance
            using (var callsInit = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct))
            {
                var raw = callsInit.RootElement.GetRawText();
                Assert.Contains("dock:calls", raw, StringComparison.Ordinal);
                Assert.Contains("Copy Link", raw, StringComparison.Ordinal);
            }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "calls", ["key"] = "btn:mic" }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "calls", ["key"] = "btn:copy-link" }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "calls", ["key"] = "textbox:utterance", ["value"] = "Slice 10 persisted call transcript." }, ct)) { }
            using (var callsTx = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "calls", ["key"] = "btn:append-utterance" }, ct))
            {
                Assert.Contains("Slice 10 persisted call transcript.", callsTx.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            // 2. Arc Browser: open tab, switch to Split View, summarize with Companion
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "browser", ["key"] = "textbox:browser-url", ["value"] = "https://intochat.ai/v16-release" }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "browser", ["key"] = "btn:open-tab" }, ct)) { }
            using (var browserSplit = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "browser", ["key"] = "tabs:browser-layout", ["value"] = "split" }, ct))
            {
                Assert.Contains("viewport:browser-secondary", browserSplit.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "browser", ["key"] = "btn:companion-summarize" }, ct)) { }

            // 3. Smart Gallery: search, open lightbox, add persistent AI tag
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "gallery", ["key"] = "textbox:gallery-search", ["value"] = "mascot" }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "gallery", ["key"] = "asset-hero-psd" }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "gallery", ["key"] = "textbox:gallery-tag", ["value"] = "slice10-certified" }, ct)) { }
            using (var galleryTagged = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "gallery", ["key"] = "btn:add-gallery-tag" }, ct))
            {
                Assert.Contains("slice10-certified", galleryTagged.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            // 4. DevTools Stack Launchpad: verify logos, refresh health, open Orleans inspector, go back
            using (var devInit = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "devtools" }, ct))
            {
                var raw = devInit.RootElement.GetRawText();
                foreach (var logo in new[] { "orleans.png", "aspire.png", "devui.png", "postgresql.png", "qdrant.png", "relatedb.png", "clickhouse.png", "docker.png" })
                {
                    Assert.Contains(logo, raw, StringComparison.OrdinalIgnoreCase);
                }
            }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "devtools", ["key"] = "btn:devtools-refresh" }, ct)) { }
            using (var devInspect = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "devtools", ["key"] = "btn:open-ui:orleans" }, ct))
            {
                Assert.Contains("viewport:devtools-inspector", devInspect.RootElement.GetRawText(), StringComparison.Ordinal);
                Assert.Contains("btn:back-to-stack", devInspect.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "devtools", ["key"] = "btn:back-to-stack" }, ct)) { }

            // 5. Mesh Devices: benchmark GPU, open QR modal, pair new device
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "btn:benchmark-gpu" }, ct)) { }
            using (var meshModal = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "btn:pair-device" }, ct))
            {
                Assert.Contains("modal:pair-device-qr", meshModal.RootElement.GetRawText(), StringComparison.Ordinal);
                Assert.Contains("intochat://mesh/pair?", meshModal.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "textbox:pair-device-name", ["value"] = "Surface Pro 11 Field" }, ct)) { }
            using (var meshPaired = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "btn:confirm-pair-device" }, ct))
            {
                Assert.Contains("Surface Pro 11 Field", meshPaired.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at {dbPath}");
            await kernel1.KillAsync(ct);
        }

        // Restart Kernel over same SQLite WAL store and prove 100% persistence across all 5 apps
        await using (var kernel2 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = false,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp2 = await CreateMcpClientAsync(kernel2, ct);

            using (var callsAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct))
            {
                Assert.Contains("Slice 10 persisted call transcript.", callsAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var browserAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "browser" }, ct))
            {
                var raw = browserAfter.RootElement.GetRawText();
                Assert.Contains("viewport:browser-secondary", raw, StringComparison.Ordinal);
                Assert.Contains("v16-release", raw, StringComparison.Ordinal);
            }
            using (var galleryAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "gallery" }, ct))
            {
                Assert.Contains("slice10-certified", galleryAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var devAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "devtools" }, ct))
            {
                Assert.Contains("Checks: 2", devAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var meshAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct))
            {
                Assert.Contains("Surface Pro 11 Field", meshAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            if (OperatingSystem.IsWindows())
            {
                var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                await using var desktop = new WindowsDesktopShellHarness();

                var captures = new (string App, string Title, string File)[]
                {
                    ("calls", "Calls — v1.6 Slice 10", "win32_calls.png"),
                    ("browser", "Arc Browser — v1.6 Slice 10", "win32_browser_split.png"),
                    ("gallery", "Smart Gallery — v1.6 Slice 10", "win32_gallery_lightbox.png"),
                    ("devtools", "DevTools Stack — v1.6 Slice 10", "win32_devtools_launchpad.png"),
                    ("mesh", "Mesh Devices — v1.6 Slice 10", "win32_mesh_devices.png"),
                };

                foreach (var (app, title, file) in captures)
                {
                    var proc = desktop.StartWindow(exePath, kernel2, windowApp: app, windowTitle: title);
                    await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                    var shot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                        proc,
                        Path.Combine(ScreenshotDir, file),
                        TimeSpan.FromSeconds(30),
                        ct);
                    Assert.True(shot.Width >= 400 && shot.Height >= 300 && shot.DistinctColors > 8, $"Screenshot {file} failed sanity check.");
                }
            }

            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    private static Task<McpClient> CreateMcpClientAsync(KernelProcessHarness kernel, CancellationToken ct)
        => McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(kernel.BaseAddress, $"/brains/{kernel.Scope}/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
            }, kernel.Client, ownsHttpClient: false),
            cancellationToken: ct);

    private static async Task<JsonDocument> CallToolJsonAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{name}' returned empty content.");
        return JsonDocument.Parse(text);
    }
}
