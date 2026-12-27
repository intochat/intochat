using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice02McpTelemetryDurabilityFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_02";

    [Fact]
    public async Task CommandCenterAndCallsWorkOverMcpPersistAcrossRestartAndRenderWin32Windows()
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
            Assert.Contains("console", appIds);
            Assert.Contains("settings", appIds);

            using var consoleInit = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "console" }, ct);
            var initText = consoleInit.RootElement.GetRawText();
            Assert.Contains("row:profile", initText, StringComparison.Ordinal);
            Assert.Contains("row:settings-artcraft", initText, StringComparison.Ordinal);
            Assert.Contains("row:recent-book1", initText, StringComparison.Ordinal);
            Assert.Contains("row:devtools", initText, StringComparison.Ordinal);

            using var actDark = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "console",
                ["key"] = "textbox:query",
                ["value"] = "dark",
            }, ct);
            Assert.True(actDark.RootElement.GetProperty("accepted").GetBoolean());
            Assert.Contains("toggle:dark-mode", actDark.RootElement.GetRawText(), StringComparison.Ordinal);

            using var actToggle = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "console",
                ["key"] = "toggle:dark-mode",
            }, ct);
            Assert.True(actToggle.RootElement.GetProperty("accepted").GetBoolean());

            using var actAskQuery = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "console",
                ["key"] = "textbox:query",
                ["value"] = "summarize Q4 margin variance",
            }, ct);
            Assert.True(actAskQuery.RootElement.GetProperty("accepted").GetBoolean());
            var askRaw = actAskQuery.RootElement.GetRawText();
            Assert.Contains("row:ask-assistant", askRaw, StringComparison.Ordinal);
            Assert.Contains("Ask Assistant:", askRaw, StringComparison.Ordinal);
            Assert.DoesNotContain("Ask Ino", askRaw, StringComparison.OrdinalIgnoreCase);

            using var actAskDispatch = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "console",
                ["key"] = "row:ask-assistant",
            }, ct);
            Assert.True(actAskDispatch.RootElement.GetProperty("accepted").GetBoolean());

            using var callsSnap = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "calls" }, ct);
            Assert.Equal("calls", callsSnap.RootElement.GetProperty("appId").GetString());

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
            using var consoleRestored = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "console" }, ct);
            var restoredRaw = consoleRestored.RootElement.GetRawText();
            Assert.Contains("summarize Q4 margin variance", restoredRaw, StringComparison.Ordinal);
            Assert.Contains("row:ask-assistant", restoredRaw, StringComparison.Ordinal);

            if (OperatingSystem.IsWindows())
            {
                var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                await using var desktop = new WindowsDesktopShellHarness();

                var settingsProc = desktop.StartWindow(exePath, kernel2, windowApp: "settings", windowTitle: "IntoChat Settings — Slice 02");
                await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                var settingsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    settingsProc,
                    Path.Combine(ScreenshotDir, "win32_settings_bounded.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(settingsShot.Width >= 400 && settingsShot.Height >= 300 && settingsShot.DistinctColors > 8);

                var consoleProc = desktop.StartWindow(exePath, kernel2, windowKind: "console", windowTitle: "Command Center");
                await Task.Delay(TimeSpan.FromMilliseconds(1800), ct);
                var consoleShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    consoleProc,
                    Path.Combine(ScreenshotDir, "win32_command_center.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(consoleShot.Width >= 300 && consoleShot.Height >= 200 && consoleShot.DistinctColors > 8);

                var orbProc = desktop.StartWindow(exePath, kernel2, windowKind: "orb", windowTitle: "Ino");
                await Task.Delay(TimeSpan.FromMilliseconds(1800), ct);
                Assert.False(orbProc.HasExited, "Expected Floating Companion orb process to remain running.");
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
