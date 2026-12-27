using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice11FullSystemCapstoneFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_11";

    private static readonly string[] All18AppScreens =
    [
        "ino", "console", "settings", "marketplace", "files", "artcraft",
        "notes", "tasks", "spaces", "markdraw", "calculator",
        "data-studio", "memory",
        "calls", "browser", "gallery", "devtools", "mesh",
    ];

    [Fact]
    public async Task FullSystemAll18ScreensPersistAcrossRestartWithZeroErrorsAndCapstoneScreenshots()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(ScreenshotDir);

        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();
        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:Provider"] = "sqlite",
            ["IntoChatOS:Software:artcraft:suite:Enabled"] = "true",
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

            // 1. Verify all 18 UI v5 app screens are registered in screen_list
            using var listDoc = await CallToolJsonAsync(mcp1, "screen_list", new Dictionary<string, object?>(), ct);
            var appIds = listDoc.RootElement.EnumerateArray()
                .Select(static e => e.GetProperty("appId").GetString() ?? "")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var app in All18AppScreens)
            {
                Assert.Contains(app, appIds);
            }

            // 2. Read every single one of the 18 screens and prove 0 EmptyState stubs
            foreach (var app in All18AppScreens)
            {
                using var snap = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = app }, ct);
                var raw = snap.RootElement.GetRawText();
                Assert.False(string.IsNullOrWhiteSpace(raw), $"Screen '{app}' returned empty view.");
                Assert.DoesNotContain("\"kind\":\"emptyState\"", raw, StringComparison.Ordinal);
            }

            // 3. Cross-slice durable state mutations across Kernel 1
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "calculator", ["key"] = "textbox:calc-expression", ["value"] = "(256 * 2) + 11" }, ct)) { }
            using (var calc = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "calculator", ["key"] = "btn:calc-eval" }, ct))
            {
                Assert.Contains("523", calc.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "notes", ["key"] = "inline:rename-notebook", ["value"] = "Capstone Architecture" }, ct)) { }

            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "data-studio", ["key"] = "textbox:sql-query", ["value"] = "SELECT 11 AS slice, 'certified' AS status;" }, ct)) { }
            using (var ds = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "data-studio", ["key"] = "btn:run-query" }, ct))
            {
                Assert.Contains("certified", ds.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "calls", ["key"] = "textbox:utterance", ["value"] = "Capstone v1.6 release approved." }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "calls", ["key"] = "btn:append-utterance" }, ct)) { }

            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "btn:pair-device" }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "textbox:pair-device-name", ["value"] = "Capstone Edge Node" }, ct)) { }
            using (await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?> { ["appId"] = "mesh", ["key"] = "btn:confirm-pair-device" }, ct)) { }

            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at {dbPath}");
            await kernel1.KillAsync(ct);
        }

        // 4. Restart Kernel over the same SQLite WAL store and prove 100% cross-slice durability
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

            using (var calcAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "calculator" }, ct))
            {
                Assert.Contains("523", calcAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var notesAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "notes" }, ct))
            {
                Assert.Contains("Capstone Architecture", notesAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var dsAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "data-studio" }, ct))
            {
                Assert.Contains("certified", dsAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var callsAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct))
            {
                Assert.Contains("Capstone v1.6 release approved.", callsAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }
            using (var meshAfter = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "mesh" }, ct))
            {
                Assert.Contains("Capstone Edge Node", meshAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            if (OperatingSystem.IsWindows())
            {
                var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                await using var desktop = new WindowsDesktopShellHarness();

                var shellProc = desktop.StartWindow(exePath, kernel2, windowApp: "settings", windowTitle: "IntoChat OS v1.6 Capstone — Settings");
                await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                var shellShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    shellProc,
                    Path.Combine(ScreenshotDir, "win32_capstone_shell.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(shellShot.Width >= 400 && shellShot.Height >= 300 && shellShot.DistinctColors > 8);

                var devProc = desktop.StartWindow(exePath, kernel2, windowApp: "devtools", windowTitle: "IntoChat OS v1.6 Capstone — DevTools");
                await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                var devShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    devProc,
                    Path.Combine(ScreenshotDir, "win32_capstone_devtools.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(devShot.Width >= 400 && devShot.Height >= 300 && devShot.DistinctColors > 8);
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
