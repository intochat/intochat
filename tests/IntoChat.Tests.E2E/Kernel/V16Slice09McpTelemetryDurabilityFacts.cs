using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice09McpTelemetryDurabilityFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_09";

    [Fact]
    public async Task DataStudioAndBrainMemoryPersistAcrossRestartWithZeroErrorsAndWin32Screenshots()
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

            Assert.Contains("data-studio", appIds);
            Assert.Contains("memory", appIds);

            // 1. Data Studio: verify all 5 official DB logos, execute SQL, switch vector/graph, connect datasource
            using (var dsInitial = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "data-studio" }, ct))
            {
                var raw = dsInitial.RootElement.GetRawText();
                foreach (var asset in new[] { "sqlite.png", "postgresql.png", "clickhouse.png", "qdrant.png", "relatedb.png" })
                {
                    Assert.Contains(asset, raw, StringComparison.OrdinalIgnoreCase);
                }
            }

            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "textbox:sql-query",
                ["value"] = "SELECT 42 AS answer, 'sqlite-wal' AS engine;",
            }, ct)) { }
            using (var sqlRun = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "btn:run-query",
            }, ct))
            {
                var raw = sqlRun.RootElement.GetRawText();
                Assert.Contains("42", raw, StringComparison.Ordinal);
                Assert.Contains("sqlite-wal", raw, StringComparison.Ordinal);
            }

            // Switch to vector and graph tabs, then back to sql
            using (var vecTab = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "tabs:data-mode",
                ["value"] = "vector",
            }, ct))
            {
                Assert.Contains("Qdrant Top-K Hits", vecTab.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var graphTab = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "tabs:data-mode",
                ["value"] = "graph",
            }, ct))
            {
                Assert.Contains("GROUNDED_IN", graphTab.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "tabs:data-mode",
                ["value"] = "sql",
            }, ct)) { }

            // Connect Datasource modal -> PIN-Vault (zero plaintext in View JSON!)
            const string secretToken = "pg-secret-never-leak-99182";
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "btn:connect-datasource",
            }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "textbox:ds-alias",
                ["value"] = "analytics-warehouse",
            }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "textbox:ds-endpoint",
                ["value"] = "postgresql://analytics.internal:5432/prod",
            }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "textbox:ds-secret",
                ["value"] = secretToken,
            }, ct)) { }
            using (var savedDs = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "data-studio",
                ["key"] = "btn:save-connect",
            }, ct))
            {
                var raw = savedDs.RootElement.GetRawText();
                Assert.Contains("analytics-warehouse", raw, StringComparison.Ordinal);
                Assert.DoesNotContain(secretToken, raw, StringComparison.Ordinal);
            }

            // 2. Brain Memory: search, filter chips, export, and Forget Selected (tombstone)
            using (var memInitial = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "memory" }, ct))
            {
                Assert.Contains("Prefers Ctrl + / hotkey", memInitial.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var memSearch = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "memory",
                ["key"] = "textbox:memory-search",
                ["value"] = "Ctrl",
            }, ct))
            {
                Assert.Contains("Prefers Ctrl + / hotkey", memSearch.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "memory",
                ["key"] = "chips:memory-kind",
                ["value"] = "preference",
            }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "memory",
                ["key"] = "chips:memory-kind",
                ["value"] = "all",
            }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "memory",
                ["key"] = "textbox:memory-search",
                ["value"] = "",
            }, ct)) { }
            using (var memExport = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "memory",
                ["key"] = "btn:export-memory",
            }, ct))
            {
                Assert.Contains("Exported", memExport.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var memForget = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "memory",
                ["key"] = "btn:forget-selected",
            }, ct))
            {
                Assert.Contains("tombstoned", memForget.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
            }

            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at {dbPath}");
            await kernel1.KillAsync(ct);
        }

        // Restart Kernel over the same SQLite WAL store and prove 100% state persistence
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

            using (var dsAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "data-studio" }, ct))
            {
                var raw = dsAfter.RootElement.GetRawText();
                Assert.Contains("analytics-warehouse", raw, StringComparison.Ordinal);
                Assert.Contains("42", raw, StringComparison.Ordinal);
            }
            using (var memAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "memory" }, ct))
            {
                var raw = memAfter.RootElement.GetRawText();
                Assert.Contains("tombstoned", raw, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Prefers Ctrl + / hotkey", raw, StringComparison.Ordinal);
            }

            if (OperatingSystem.IsWindows())
            {
                var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                await using var desktop = new WindowsDesktopShellHarness();

                var dsProc = desktop.StartWindow(exePath, kernel2, windowApp: "data-studio", windowTitle: "Data Studio — v1.6 Slice 09");
                await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                var dsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    dsProc,
                    Path.Combine(ScreenshotDir, "win32_data_studio.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(dsShot.Width >= 400 && dsShot.Height >= 300 && dsShot.DistinctColors > 8);

                var memProc = desktop.StartWindow(exePath, kernel2, windowApp: "memory", windowTitle: "Brain Memory — v1.6 Slice 09");
                await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                var memShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    memProc,
                    Path.Combine(ScreenshotDir, "win32_brain_memory.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(memShot.Width >= 400 && memShot.Height >= 300 && memShot.DistinctColors > 8);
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
