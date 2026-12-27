using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice04McpTelemetryDurabilityFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_04";

    private const uint WdaExcludeFromCapture = 0x00000011u;

    private static readonly string[] All14Sections =
    [
        "general", "appearance", "desktop", "ai", "vault", "apps", "connections",
        "artcraft", "files", "voice", "people", "notifications", "keyboard", "danger",
    ];

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowDisplayAffinity(nint hWnd, out uint pdwAffinity);

    [Fact]
    public async Task Settings14SectionsAndIsolatedSecureVaultPersistAcrossRestartWithZeroPlaintextLeaks()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(ScreenshotDir);

        const string secret1 = "sk-or-v1-livevault-9c4e";
        const string secret1Rotated = "sk-or-v1-liverotated-8f2a";
        const string secret2Durable = "sk-proj-durablevault-4d1b";

        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();
        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:Provider"] = "sqlite",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
        };
        var dbPath = Path.Combine(durableHome.Path, "state", "orleans.db");
        string kernel1Diag;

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
            Assert.Contains("settings", appIds);
            Assert.Contains("vault-prompt", appIds);

            // Walk all 14 Settings sections over /mcp
            foreach (var section in All14Sections)
            {
                using var actSec = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "settings",
                    ["key"] = "nav:settings",
                    ["value"] = section,
                }, ct);
                Assert.True(
                    actSec.RootElement.GetProperty("accepted").GetBoolean(),
                    $"Expected section '{section}' accepted=true, got: {actSec.RootElement.GetRawText()}");
                var raw = actSec.RootElement.GetRawText();
                Assert.Contains("nav:settings", raw, StringComparison.Ordinal);
            }

            // Search filter + clear
            using (var searchVault = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = "textbox:settings-search",
                ["value"] = "Vault",
            }, ct))
            {
                Assert.True(searchVault.RootElement.GetProperty("accepted").GetBoolean());
                Assert.Contains("API Keys", searchVault.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (var searchClear = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = "textbox:settings-search",
                ["value"] = "",
            }, ct))
            {
                Assert.True(searchClear.RootElement.GetProperty("accepted").GetBoolean());
            }

            // Select Vault section and verify 1Password & Vaultwarden contributors + btn:add-secret
            using (var vaultView = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "settings",
                ["key"] = "nav:settings",
                ["value"] = "vault",
            }, ct))
            {
                var raw = vaultView.RootElement.GetRawText();
                Assert.Contains("btn:add-secret", raw, StringComparison.Ordinal);
                Assert.Contains("1Password Connect", raw, StringComparison.Ordinal);
                Assert.Contains("Vaultwarden", raw, StringComparison.Ordinal);
            }

            // Owner Presence (Actor.Person, exact Flutter SecureWindow path) adds, rotates, and removes secrets
            await OwnerActAsync(kernel1, "vault-prompt", "vault-prompt.save", new { name = "OPENROUTER_API_KEY", value = secret1 }, ct);

            using (var afterAdd = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "settings" }, ct))
            {
                var raw = afterAdd.RootElement.GetRawText();
                Assert.Contains("OPENROUTER_API_KEY", raw, StringComparison.Ordinal);
                Assert.Contains("9c4e", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("livevault", raw, StringComparison.Ordinal);
            }

            await OwnerActAsync(kernel1, "settings", "settings.vault.rotate", new { name = "OPENROUTER_API_KEY", value = secret1Rotated }, ct);

            using (var afterRotate = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "settings" }, ct))
            {
                var raw = afterRotate.RootElement.GetRawText();
                Assert.Contains("8f2a", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("liverotated", raw, StringComparison.Ordinal);
            }

            await OwnerActAsync(kernel1, "settings", "settings.vault.remove", new { name = "OPENROUTER_API_KEY" }, ct);
            await OwnerActAsync(kernel1, "vault-prompt", "vault-prompt.save", new { name = "OPENAI_API_KEY", value = secret2Durable }, ct);

            Assert.True(File.Exists(dbPath), $"Expected SQLite WAL database at {dbPath}");
            kernel1Diag = kernel1.ReadDiagnostics();
            await kernel1.KillAsync(ct);
        }

        Assert.DoesNotContain("livevault", kernel1Diag, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("liverotated", kernel1Diag, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("durablevault", kernel1Diag, StringComparison.OrdinalIgnoreCase);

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
            using var restored = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "settings" }, ct);
            var restoredRaw = restored.RootElement.GetRawText();
            Assert.Contains("OPENAI_API_KEY", restoredRaw, StringComparison.Ordinal);
            Assert.Contains("4d1b", restoredRaw, StringComparison.Ordinal);
            Assert.DoesNotContain("OPENROUTER_API_KEY", restoredRaw, StringComparison.Ordinal);
            Assert.DoesNotContain("durablevault", restoredRaw, StringComparison.Ordinal);

            if (OperatingSystem.IsWindows())
            {
                var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                await using var desktop = new WindowsDesktopShellHarness();

                var settingsProc = desktop.StartWindow(exePath, kernel2, windowApp: "settings", windowTitle: "IntoChat Settings — v1.6 Slice 04");
                await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                var settingsShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    settingsProc,
                    Path.Combine(ScreenshotDir, "win32_settings_14_sections_vault.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(settingsShot.Width >= 400 && settingsShot.Height >= 300 && settingsShot.DistinctColors > 8);

                var secureProc = desktop.StartWindow(exePath, kernel2, windowApp: "vault-prompt", windowKind: "secure", windowTitle: "IntoChat PIN-Vault — SecureWindow");
                await Task.Delay(TimeSpan.FromMilliseconds(2000), ct);
                var secureHwnd = Win32WindowCapture.FindMainWindowForProcess(secureProc.Id);
                Assert.NotEqual(0, secureHwnd);
                Assert.True(GetWindowDisplayAffinity(secureHwnd, out var affinity), "GetWindowDisplayAffinity failed.");
                Assert.Equal(WdaExcludeFromCapture, affinity);
            }

            var kernel2Diag = kernel2.ReadDiagnostics();
            Assert.DoesNotContain("durablevault", kernel2Diag, StringComparison.OrdinalIgnoreCase);
            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }

    private static async Task OwnerActAsync(KernelProcessHarness kernel, string appId, string signal, object args, CancellationToken ct)
    {
        using var resp = await kernel.Client.PostAsJsonAsync(
            $"/brains/{kernel.Scope}/act",
            new { neuron = $"{kernel.Scope}/apps/{appId}/view", target = ".", signal, args },
            ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        Assert.True(resp.IsSuccessStatusCode, $"Owner act '{appId}/{signal}' failed with {(int)resp.StatusCode}: {body}");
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
