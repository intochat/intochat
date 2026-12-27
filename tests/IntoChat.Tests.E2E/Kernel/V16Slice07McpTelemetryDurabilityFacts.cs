using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice07McpTelemetryDurabilityFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_07";

    [Fact]
    public async Task ArtCraftHubHostHtmlDirectCtrlSSaveAndRecentFilesPersistAcrossRestartWithZeroErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(ScreenshotDir);

        var tempDir = Path.Combine(Path.GetTempPath(), $"v16-slice07-artcraft-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var leasedFile = Path.Combine(tempDir, "demo.figcraft");
        var v1Bytes = Encoding.UTF8.GetBytes("{\"schema\":\"figcraft-v5\",\"title\":\"Demo v1\"}");
        var v2Bytes = Encoding.UTF8.GetBytes("{\"schema\":\"figcraft-v5\",\"title\":\"Demo v2 Saved via craft-web-host\"}");
        await File.WriteAllBytesAsync(leasedFile, v1Bytes, ct);

        try
        {
            await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
            using var durableHome = new TestHome();
            var extraConfig = new Dictionary<string, string?>
            {
                ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                ["IntoChatOS:Storage:Provider"] = "sqlite",
                ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
                ["IntoChatOS:Software:artcraft:suite:Enabled"] = "true",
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
                Assert.Contains("artcraft", appIds);

                using (var hubView = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "artcraft" }, ct))
                {
                    var raw = hubView.RootElement.GetRawText();
                    Assert.Contains("All Apps (17)", raw, StringComparison.Ordinal);
                    Assert.Contains("Recent Files", raw, StringComparison.Ordinal);
                    Assert.Contains("craft-web-host", raw, StringComparison.Ordinal);
                    Assert.Contains("FigCraft", raw, StringComparison.Ordinal);
                    Assert.Contains("GridCraft", raw, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"kind\":\"emptyState\"", raw, StringComparison.Ordinal);
                }

                // Verify same-origin host.html wrapper for craft-web-host
                var hostHtmlResp = await kernel1.Client.GetAsync("/artcraft/figcraft/host.html", ct);
                Assert.True(hostHtmlResp.IsSuccessStatusCode, $"GET /artcraft/figcraft/host.html returned {(int)hostHtmlResp.StatusCode}");
                var hostHtml = await hostHtmlResp.Content.ReadAsStringAsync(ct);
                Assert.Contains("host=parent&save=managed", hostHtml, StringComparison.Ordinal);

                // Exercise live craft-web-host leased-file GET + atomic PUT (Direct Ctrl+S)
                var readUrl = $"/api/artcraft/leased-file?brain={Uri.EscapeDataString(kernel1.Scope)}&studio=figcraft&path={Uri.EscapeDataString(leasedFile)}";
                var readResp = await kernel1.Client.GetAsync(readUrl, ct);
                Assert.True(readResp.IsSuccessStatusCode, $"GET leased-file failed with {(int)readResp.StatusCode}");
                Assert.Equal(v1Bytes, await readResp.Content.ReadAsByteArrayAsync(ct));

                var saveUrl = $"/api/artcraft/leased-file?brain={Uri.EscapeDataString(kernel1.Scope)}&studio=figcraft&path={Uri.EscapeDataString(leasedFile)}&saveId=save-1";
                using var putContent = new ByteArrayContent(v2Bytes);
                putContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                var saveResp = await kernel1.Client.PutAsync(saveUrl, putContent, ct);
                var saveBody = await saveResp.Content.ReadAsStringAsync(ct);
                Assert.True(saveResp.IsSuccessStatusCode, $"PUT leased-file failed with {(int)saveResp.StatusCode}: {saveBody}");
                Assert.Contains("\"id\":\"save-1\"", saveBody, StringComparison.Ordinal);
                using (var saveDoc = JsonDocument.Parse(saveBody))
                {
                    var rollbackCid = saveDoc.RootElement.GetProperty("rollbackCid").GetString();
                    Assert.False(string.IsNullOrWhiteSpace(rollbackCid));
                    Assert.Equal(64, rollbackCid!.Length);
                }
                Assert.Equal(v2Bytes, await File.ReadAllBytesAsync(leasedFile, ct));

                // Switch ArtCraft Hub to Recent Files and verify demo.figcraft is listed
                using (var recentTab = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "artcraft",
                    ["key"] = "tabs:artcraft",
                    ["value"] = "recent",
                }, ct))
                {
                    var raw = recentTab.RootElement.GetRawText();
                    Assert.Contains("demo.figcraft", raw, StringComparison.Ordinal);
                    Assert.Contains("Open in FigCraft", raw, StringComparison.Ordinal);
                }

                // Invoke artcraft_studios_list & GridCraft formula tool over /mcp
                using (var studiosDoc = await CallToolJsonAsync(mcp1, "artcraft_studios_list", new Dictionary<string, object?>(), ct))
                {
                    Assert.Contains("gridcraft", studiosDoc.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
                }

                // Seed q4_budget.csv into workspace storage before invoking GridCraft formula tool
                using (var csvContent = new StringContent("Item,Q1,Q2\nRevenue,100,200\nTotal,=SUM(B2:C2),0\n", Encoding.UTF8, "text/csv"))
                {
                    var seedResp = await kernel1.Client.PutAsync($"/brains/{Uri.EscapeDataString(kernel1.Scope)}/workspace-files/q4_budget.csv", csvContent, ct);
                    Assert.True(seedResp.IsSuccessStatusCode, $"PUT workspace-files/q4_budget.csv failed with {(int)seedResp.StatusCode}");
                }

                using (var gridToolDoc = await CallToolJsonAsync(mcp1, "artcraft_tool_call", new Dictionary<string, object?>
                {
                    ["studio"] = "gridcraft",
                    ["tool"] = "sheet.recalculate",
                    ["documentPath"] = "q4_budget.csv",
                }, ct))
                {
                    Assert.False(gridToolDoc.RootElement.GetProperty("isError").GetBoolean());
                }

                Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at {dbPath}");
                await kernel1.KillAsync(ct);
            }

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

                // Verify durable Recent Files state after restart
                using (var restored = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "artcraft" }, ct))
                {
                    var raw = restored.RootElement.GetRawText();
                    Assert.Contains("demo.figcraft", raw, StringComparison.Ordinal);
                }

                // Switch back to All Apps tab for Win32 screenshot
                using (var allTab = await CallToolJsonAsync(mcp2, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "artcraft",
                    ["key"] = "tabs:artcraft",
                    ["value"] = "all",
                }, ct))
                {
                    Assert.True(allTab.RootElement.GetProperty("accepted").GetBoolean());
                }

                if (OperatingSystem.IsWindows())
                {
                    var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                    await using var desktop = new WindowsDesktopShellHarness();

                    var hubProc = desktop.StartWindow(exePath, kernel2, windowApp: "artcraft", windowTitle: "ArtCraft Creative Suite — v1.6 Slice 07");
                    await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                    var hubShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                        hubProc,
                        Path.Combine(ScreenshotDir, "win32_artcraft_hub.png"),
                        TimeSpan.FromSeconds(30),
                        ct);
                    Assert.True(hubShot.Width >= 400 && hubShot.Height >= 300 && hubShot.DistinctColors > 8);

                    var figProc = desktop.StartWindow(exePath, kernel2, windowApp: "figcraft", windowTitle: "demo.figcraft — FigCraft");
                    await Task.Delay(TimeSpan.FromMilliseconds(4500), ct);
                    var figShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                        figProc,
                        Path.Combine(ScreenshotDir, "win32_figcraft_studio.png"),
                        TimeSpan.FromSeconds(30),
                        ct);
                    Assert.True(figShot.Width >= 400 && figShot.Height >= 300 && figShot.DistinctColors > 8);
                }

                kernel2.AssertZeroConsoleErrors();
            }

            otlp.AssertZeroErrors(includeClientSpans: false);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); }
                catch (IOException) { }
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

    private static async Task<JsonDocument> CallToolJsonAsync(McpClient client, string name, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: ct);
        var text = string.Join('\n', result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        Assert.False(string.IsNullOrWhiteSpace(text), $"MCP tool '{name}' returned empty content.");
        return JsonDocument.Parse(text);
    }
}
