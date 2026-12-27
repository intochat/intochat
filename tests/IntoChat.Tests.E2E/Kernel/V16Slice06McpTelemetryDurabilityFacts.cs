using System.Text;
using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice06McpTelemetryDurabilityFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_06";

    [Fact]
    public async Task FilesExplorerMultiSourceMountsFiltersGridToggleAndCustodyPersistAcrossRestartWithZeroErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(ScreenshotDir);

        var tempDownloadsRoot = Path.Combine(Path.GetTempPath(), $"v16-slice06-files-{Guid.NewGuid():N}", "Downloads");
        Directory.CreateDirectory(tempDownloadsRoot);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(tempDownloadsRoot, "Book1.xlsx"), Encoding.UTF8.GetBytes("PK\x03\x04-gridcraft-book1-q4-forecast"), ct);
            await File.WriteAllBytesAsync(Path.Combine(tempDownloadsRoot, "IntoChat OS UI Kit.figcraft"), Encoding.UTF8.GetBytes("{\"schema\":\"figcraft-v5\",\"pages\":20}"), ct);
            await File.WriteAllBytesAsync(Path.Combine(tempDownloadsRoot, "Q4_Targets_2026.pdf"), Encoding.UTF8.GetBytes("%PDF-1.7 IntoChat Q4 Targets 2026"), ct);
            await File.WriteAllBytesAsync(Path.Combine(tempDownloadsRoot, "Investor_Deck.deckcraft"), Encoding.UTF8.GetBytes("{\"slides\":14,\"title\":\"IntoChat OS v1.6\"}"), ct);

            await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
            using var durableHome = new TestHome();
            var extraConfig = new Dictionary<string, string?>
            {
                ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
                ["IntoChatOS:Storage:Provider"] = "sqlite",
                ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
                ["IntoChatOS:Software:intochat:files:DefaultConsentedRoots:0"] = tempDownloadsRoot,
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
                Assert.Contains("files", appIds);

                string book1MenuKey;
                using (var initial = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "files" }, ct))
                {
                    var raw = initial.RootElement.GetRawText().Replace("\\u00B7", "·", StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("Book1.xlsx", raw, StringComparison.Ordinal);
                    Assert.Contains("gridcraft.png", raw, StringComparison.Ordinal);
                    Assert.Contains("Local · Downloads", raw, StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("Open in GridCraft", raw, StringComparison.Ordinal);
                    Assert.DoesNotContain("\"kind\":\"emptyState\"", raw, StringComparison.Ordinal);

                    book1MenuKey = initial.RootElement
                        .GetProperty("controls")
                        .EnumerateArray()
                        .Select(static c => c.GetProperty("key").GetString() ?? "")
                        .First(static k => k.StartsWith("btn:menu:", StringComparison.Ordinal) && k.Contains("Book1.xlsx", StringComparison.OrdinalIgnoreCase));
                }

                // Search "Book1" and clear
                using (var searchDoc = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "files",
                    ["key"] = "textbox:files-search",
                    ["value"] = "Book1",
                }, ct))
                {
                    Assert.True(searchDoc.RootElement.GetProperty("accepted").GetBoolean());
                    Assert.Contains("Book1.xlsx", searchDoc.RootElement.GetRawText(), StringComparison.Ordinal);
                }

                using (var clearSearch = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "files",
                    ["key"] = "textbox:files-search",
                    ["value"] = "",
                }, ct))
                {
                    Assert.True(clearSearch.RootElement.GetProperty("accepted").GetBoolean());
                }

                // Filter by Spreadsheets and back to All
                using (var filterDoc = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "files",
                    ["key"] = "chips:files-filter",
                    ["value"] = "spreadsheets",
                }, ct))
                {
                    Assert.True(filterDoc.RootElement.GetProperty("accepted").GetBoolean());
                    Assert.Contains("Book1.xlsx", filterDoc.RootElement.GetRawText(), StringComparison.Ordinal);
                }

                using (var resetFilter = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "files",
                    ["key"] = "chips:files-filter",
                    ["value"] = "all",
                }, ct))
                {
                    Assert.True(resetFilter.RootElement.GetProperty("accepted").GetBoolean());
                }

                // Toggle to Thumbnail Grid mode
                using (var gridMode = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "files",
                    ["key"] = "btn:toggle-view-mode",
                }, ct))
                {
                    var raw = gridMode.RootElement.GetRawText();
                    Assert.Contains("grid-card:", raw, StringComparison.Ordinal);
                    Assert.Contains("List View", raw, StringComparison.Ordinal);
                }

                // Open FileContextMenu and verify Open in GridCraft intent
                using (var ctxMenu = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "files",
                    ["key"] = book1MenuKey,
                }, ct))
                {
                    var raw = ctxMenu.RootElement.GetRawText();
                    Assert.Contains("modal:file-context-menu", raw, StringComparison.Ordinal);
                    Assert.Contains("Open in GridCraft", raw, StringComparison.Ordinal);
                    Assert.Contains("gridcraft", raw, StringComparison.OrdinalIgnoreCase);
                }

                // Close context menu cleanly before restart
                using (var closeMenu = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "files",
                    ["key"] = "modal:file-context-menu",
                }, ct))
                {
                    Assert.True(closeMenu.RootElement.GetProperty("accepted").GetBoolean());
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

                // Verify durable Grid view mode & leased Downloads files after restart
                using (var restored = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "files" }, ct))
                {
                    var raw = restored.RootElement.GetRawText();
                    Assert.Contains("grid-card:", raw, StringComparison.Ordinal);
                    Assert.Contains("Book1.xlsx", raw, StringComparison.Ordinal);
                    Assert.Contains("List View", raw, StringComparison.Ordinal);
                }

                if (OperatingSystem.IsWindows())
                {
                    var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                    await using var desktop = new WindowsDesktopShellHarness();

                    var gridProc = desktop.StartWindow(exePath, kernel2, windowApp: "files", windowTitle: "IntoChat Files — Thumbnail Grid View");
                    await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                    var gridShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                        gridProc,
                        Path.Combine(ScreenshotDir, "win32_files_grid_view.png"),
                        TimeSpan.FromSeconds(30),
                        ct);
                    Assert.True(gridShot.Width >= 400 && gridShot.Height >= 300 && gridShot.DistinctColors > 8);

                    // Toggle to List View and capture List View screenshot
                    using var toList = await CallToolJsonAsync(mcp2, "screen_act", new Dictionary<string, object?>
                    {
                        ["appId"] = "files",
                        ["key"] = "btn:toggle-view-mode",
                    }, ct);
                    Assert.True(toList.RootElement.GetProperty("accepted").GetBoolean());

                    var listProc = desktop.StartWindow(exePath, kernel2, windowApp: "files", windowTitle: "IntoChat Files — List View");
                    await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                    var listShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                        listProc,
                        Path.Combine(ScreenshotDir, "win32_files_list_view.png"),
                        TimeSpan.FromSeconds(30),
                        ct);
                    Assert.True(listShot.Width >= 400 && listShot.Height >= 300 && listShot.DistinctColors > 8);
                }

                kernel2.AssertZeroConsoleErrors();
            }

            otlp.AssertZeroErrors(includeClientSpans: false);
        }
        finally
        {
            var parent = Path.GetDirectoryName(tempDownloadsRoot);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
            {
                try { Directory.Delete(parent, recursive: true); }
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
