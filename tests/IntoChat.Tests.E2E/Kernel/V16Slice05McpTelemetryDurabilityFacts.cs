using System.Text.Json;
using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Tests.E2E.Desktop;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class V16Slice05McpTelemetryDurabilityFacts
{
    private const string ScreenshotDir =
        @"C:\Users\vhorb\.gemini\antigravity\brain\47686ee7-f595-4d0d-9a21-217dcbbc6a57\scratch\.agents\v16-delivery\screenshots\slice_05";

    private static readonly string[] All4Tabs = ["discover", "apps", "connectors", "installed"];

    [Fact]
    public async Task Marketplace4TabStoreConsentInstallAndUndoPersistAcrossRestartWithZeroErrors()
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
            Assert.Contains("marketplace", appIds);

            using (var initial = await CallToolJsonAsync(mcp1, "screen_read", new Dictionary<string, object?> { ["appId"] = "marketplace" }, ct))
            {
                var raw = initial.RootElement.GetRawText();
                Assert.Contains("tabs:store", raw, StringComparison.Ordinal);
                Assert.Contains("GridCraft", raw, StringComparison.Ordinal);
                Assert.Contains("FigCraft", raw, StringComparison.Ordinal);
                Assert.Contains("GitHub", raw, StringComparison.Ordinal);
                Assert.Contains("Linear", raw, StringComparison.Ordinal);
                Assert.Contains("Google Drive", raw, StringComparison.Ordinal);
                Assert.Contains("Vaultwarden", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("\"kind\":\"masterDetail\"", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("\"kind\":\"codeBlock\"", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("\"kind\":\"emptyState\"", raw, StringComparison.Ordinal);
            }

            foreach (var tab in All4Tabs)
            {
                using var actTab = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "marketplace",
                    ["key"] = "tabs:store",
                    ["value"] = tab,
                }, ct);
                Assert.True(actTab.RootElement.GetProperty("accepted").GetBoolean());
            }

            // Switch to Connectors tab, search "github", open Permission Consent modal, confirm install
            using (var connectorsTab = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "tabs:store",
                ["value"] = "connectors",
            }, ct))
            {
                Assert.True(connectorsTab.RootElement.GetProperty("accepted").GetBoolean());
            }
            using (var searchDoc = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "textbox:search",
                ["value"] = "github",
            }, ct))
            {
                Assert.True(searchDoc.RootElement.GetProperty("accepted").GetBoolean());
                Assert.Contains("btn:install:github", searchDoc.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (var consentDoc = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:install:github",
            }, ct))
            {
                var raw = consentDoc.RootElement.GetRawText();
                Assert.Contains("modal:install-consent", raw, StringComparison.Ordinal);
                Assert.Contains("Store OAuth token in PIN-Vault", raw, StringComparison.Ordinal);
                Assert.Contains("btn:confirm-install", raw, StringComparison.Ordinal);
            }

            using (var confirmDoc = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:confirm-install",
            }, ct))
            {
                Assert.True(confirmDoc.RootElement.GetProperty("accepted").GetBoolean());
            }

            using (var clearSearch = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "textbox:search",
                ["value"] = "",
            }, ct))
            {
                Assert.True(clearSearch.RootElement.GetProperty("accepted").GetBoolean());
            }

            // Verify in Installed tab, uninstall + undo
            using (var installedDoc = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "tabs:store",
                ["value"] = "installed",
            }, ct))
            {
                Assert.Contains("btn:uninstall:github", installedDoc.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (var uninstallDoc = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:uninstall:github",
            }, ct))
            {
                Assert.Contains("btn:undo-uninstall", uninstallDoc.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (var undoDoc = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:undo-uninstall",
            }, ct))
            {
                Assert.Contains("btn:uninstall:github", undoDoc.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            // Exercise Install by Link modal open + cancel
            using (var linkOpen = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:install-link",
            }, ct))
            {
                Assert.Contains("modal:install-link", linkOpen.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (var linkClose = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "btn:cancel-install-link",
            }, ct))
            {
                Assert.True(linkClose.RootElement.GetProperty("accepted").GetBoolean());
            }

            // Return to Discover tab before restart
            using (var backDiscover = await CallToolJsonAsync(mcp1, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "tabs:store",
                ["value"] = "discover",
            }, ct))
            {
                Assert.True(backDiscover.RootElement.GetProperty("accepted").GetBoolean());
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

            // Verify durable installed state in MarketplaceScreen after restart
            using (var restored = await CallToolJsonAsync(mcp2, "screen_read", new Dictionary<string, object?> { ["appId"] = "marketplace" }, ct))
            {
                var raw = restored.RootElement.GetRawText();
                Assert.Contains("btn:uninstall:github", raw, StringComparison.Ordinal);
            }

            using (var installedAfterRestart = await CallToolJsonAsync(mcp2, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "tabs:store",
                ["value"] = "installed",
            }, ct))
            {
                Assert.Contains("btn:uninstall:github", installedAfterRestart.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            using (var discoverForCapture = await CallToolJsonAsync(mcp2, "screen_act", new Dictionary<string, object?>
            {
                ["appId"] = "marketplace",
                ["key"] = "tabs:store",
                ["value"] = "discover",
            }, ct))
            {
                Assert.True(discoverForCapture.RootElement.GetProperty("accepted").GetBoolean());
            }

            if (OperatingSystem.IsWindows())
            {
                var exePath = await WindowsDesktopShellHarness.EnsureBuiltAsync(TestHome.RepoRoot(), ct);
                await using var desktop = new WindowsDesktopShellHarness();

                var storeProc = desktop.StartWindow(exePath, kernel2, windowApp: "marketplace", windowTitle: "IntoChat Marketplace — v1.6 Slice 05");
                await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                var storeShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    storeProc,
                    Path.Combine(ScreenshotDir, "win32_marketplace_4tabs_store.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(storeShot.Width >= 400 && storeShot.Height >= 300 && storeShot.DistinctColors > 8);

                // Open Permission Consent modal on Linear and capture centered overlay screenshot
                using var openConsent = await CallToolJsonAsync(mcp2, "screen_act", new Dictionary<string, object?>
                {
                    ["appId"] = "marketplace",
                    ["key"] = "btn:install:linear",
                }, ct);
                Assert.Contains("modal:install-consent", openConsent.RootElement.GetRawText(), StringComparison.Ordinal);

                var modalProc = desktop.StartWindow(exePath, kernel2, windowApp: "marketplace", windowTitle: "IntoChat Marketplace — Consent Modal");
                await Task.Delay(TimeSpan.FromMilliseconds(2200), ct);
                var modalShot = await WindowsDesktopShellHarness.CaptureSettledScreenshotAsync(
                    modalProc,
                    Path.Combine(ScreenshotDir, "win32_marketplace_consent_modal.png"),
                    TimeSpan.FromSeconds(30),
                    ct);
                Assert.True(modalShot.Width >= 400 && modalShot.Height >= 300 && modalShot.DistinctColors > 8);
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
