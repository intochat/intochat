using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class KernelFullSystemDurabilityFacts
{
    private static readonly string[] All18AppScreens =
    [
        "ino", "console", "settings", "marketplace", "files", "artcraft",
        "notes", "tasks", "spaces", "markdraw", "calculator",
        "data-studio", "memory",
        "calls", "browser", "gallery", "devtools", "mesh",
    ];

    [Fact]
    public async Task AllRegisteredScreensRenderAndPersistAcrossKernelRestartWithZeroErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();
        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:Provider"] = "postgres",
            ["IntoChatOS:Software:artcraft:suite:Enabled"] = "true",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "true",
            ["IntoChatOS:Software:postgres:postgres:ConnectionString"] = Environment.GetEnvironmentVariable("INTOCHATOS_POSTGRES_TEST_CONNECTION")
                ?? "Host=127.0.0.1;Port=5432;Database=intochat;Username=postgres;Password=intochat-test-password",
        };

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
            await using var mcp1 = await kernel1.CreateMcpClientAsync(ct: ct);

            using var listDoc = await mcp1.CallToolJsonAsync("screen_list", new Dictionary<string, object?>(), ct);
            var appIds = listDoc.RootElement.EnumerateArray()
                .Select(static e => e.GetProperty("appId").GetString() ?? "")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var app in All18AppScreens)
            {
                Assert.Contains(app, appIds);
            }

            foreach (var app in All18AppScreens)
            {
                using var snap = await mcp1.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = app }, ct);
                var raw = snap.RootElement.GetRawText();
                Assert.False(string.IsNullOrWhiteSpace(raw), $"Screen '{app}' returned empty view.");
                if (!string.Equals(app, "ino", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.DoesNotContain("\"kind\":\"emptyState\"", raw, StringComparison.Ordinal);
                }
            }

            using (await mcp1.CallToolJsonAsync("screen_act", new Dictionary<string, object?> { ["appId"] = "calculator", ["key"] = "textbox:calc-expression", ["value"] = "(256 * 2) + 11" }, ct)) { }
            using (var calc = await mcp1.CallToolJsonAsync("screen_act", new Dictionary<string, object?> { ["appId"] = "calculator", ["key"] = "btn:calc-eval" }, ct))
            {
                Assert.Contains("523", calc.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (await mcp1.CallToolJsonAsync("screen_act", new Dictionary<string, object?> { ["appId"] = "notes", ["key"] = "inline:rename-notebook", ["value"] = "System Architecture" }, ct)) { }

            using (await mcp1.CallToolJsonAsync("screen_act", new Dictionary<string, object?> { ["appId"] = "data-studio", ["key"] = "textbox:sql-query", ["value"] = "SELECT 11 AS rev, 'certified' AS status;" }, ct)) { }
            using (var ds = await mcp1.CallToolJsonAsync("screen_act", new Dictionary<string, object?> { ["appId"] = "data-studio", ["key"] = "btn:run-query" }, ct))
            {
                Assert.Contains("certified", ds.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (await mcp1.CallToolJsonAsync("screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "btn:pair-device" }, ct)) { }
            using (await mcp1.CallToolJsonAsync("screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "textbox:pair-device-name", ["value"] = "Edge Node" }, ct)) { }
            using (await mcp1.CallToolJsonAsync("screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "btn:confirm-pair-device" }, ct)) { }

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
            await using var mcp2 = await kernel2.CreateMcpClientAsync(ct: ct);

            using (var calcAfter = await mcp2.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "calculator" }, ct))
            {
                Assert.Contains("523", calcAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var notesAfter = await mcp2.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "notes" }, ct))
            {
                Assert.Contains("System Architecture", notesAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var dsAfter = await mcp2.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "data-studio" }, ct))
            {
                Assert.Contains("certified", dsAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var meshAfter = await mcp2.CallToolJsonAsync("screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct))
            {
                Assert.Contains("Edge Node", meshAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }
}
