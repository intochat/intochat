using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice03McpTelemetryDurabilityFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_03";

    [Fact]
    public async Task ChatV5RouterPopoverPersistsAcrossKernelRestartAndRendersWin32Workspace()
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
            Assert.Contains("ino", appIds);

            using var chatInit = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "chat" }, ct);
            var initRaw = chatInit.RootElement.GetRawText();
            Assert.Contains("btn:command-center", initRaw, StringComparison.Ordinal);
            Assert.Contains("btn:owner-profile", initRaw, StringComparison.Ordinal);
            Assert.Contains("btn:router-toggle", initRaw, StringComparison.Ordinal);

            using var actToggle = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "chat",
                ["key"] = "btn:router-toggle",
            }, ct);
            Assert.True(actToggle.RootElement.GetProperty("accepted").GetBoolean());
            var openRaw = actToggle.RootElement.GetRawText();
            Assert.Contains("IntoChat Auto (Smart Router)", openRaw, StringComparison.Ordinal);
            Assert.Contains("btn:model:auto", openRaw, StringComparison.Ordinal);

            using var actSelect = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "chat",
                ["key"] = "btn:model:auto",
            }, ct);
            Assert.True(actSelect.RootElement.GetProperty("accepted").GetBoolean());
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
            using var chatRestored = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "chat" }, ct);
            var restoredRaw = chatRestored.RootElement.GetRawText();
            Assert.Contains("btn:command-center", restoredRaw, StringComparison.Ordinal);
            Assert.Contains("btn:router-toggle", restoredRaw, StringComparison.Ordinal);

            if (OperatingSystem.IsWindows())
            {
                var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                await using var desktop = new WindowsDesktopShellHarness();
                var mainProc = desktop.StartWindow(exePath, kernel2, windowTitle: "IntoChat — Slice 03 Chat v5");
                await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                var shot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    mainProc,
                    Path.Combine(ScreenshotDir, "win32_chat_v5_workspace.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(shot.Width >= 400 && shot.Height >= 300 && shot.DistinctColors > 8);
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
