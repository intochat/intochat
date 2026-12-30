using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage03SupplyChainCatalogE2EFacts
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task LiveMcpVerifiedManifestsAndEnterprisePreferApachePolicyPersistAcrossRestartWithZeroErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();

        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:UseInMemory"] = "true",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
            ["IntoChatOS:AI:PreferApacheOnly"] = "true",
        };

        await using (var kernel1 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = true,
                DisableLocalOllamaProbe = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp1 = await CreateMcpClientAsync(kernel1, ct);

            // Step 4: Query IModelRegistry.ListManifestsAsync via live /mcp
            using (var manifestsDoc = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.ListManifestsAsync),
                ["arguments"] = "{}",
            }, ct))
            {
                var manifests = manifestsDoc.RootElement;
                Assert.Equal(JsonValueKind.Array, manifests.ValueKind);
                Assert.True(manifests.GetArrayLength() >= 10, "Expected verified Apache/MIT manifests.");

                foreach (var m in manifests.EnumerateArray())
                {
                    var spdx = m.GetProperty("licenseSpdx").GetString() ?? string.Empty;
                    Assert.True(
                        spdx is "MIT" or "Apache-2.0" or "BSD-3-Clause",
                        $"Expected permissive enterprise license under PreferApacheOnly, got '{spdx}'.");
                    foreach (var art in m.GetProperty("artifacts").EnumerateArray())
                    {
                        var uri = art.GetProperty("downloadUri").GetString() ?? string.Empty;
                        var sha = art.GetProperty("sha256").GetString() ?? string.Empty;
                        Assert.DoesNotContain("/resolve/main/", uri, StringComparison.OrdinalIgnoreCase);
                        Assert.Equal(64, sha.Length);
                    }
                }
            }

            // PreferApacheOnly swaps Light default away from LFM-1.0 to Apache-2.0
            using (var lightRoute = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.ResolveAsync),
                ["arguments"] = JsonSerializer.Serialize(new { role = "Light", required = "None", minContextTokens = 16_384 }, Json),
            }, ct))
            {
                var resolvedId = lightRoute.RootElement.GetProperty("modelId").GetString() ?? string.Empty;
                Assert.False(string.IsNullOrWhiteSpace(resolvedId));
                Assert.DoesNotContain("lfm3", resolvedId, StringComparison.OrdinalIgnoreCase);
            }

            // Persist an allowed Apache-2.0 role binding before kill/restart
            using (var bindRes = await CallToolJsonAsync(mcp1, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel1.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.BindRoleAsync),
                ["arguments"] = JsonSerializer.Serialize(new { role = "Medium", modelId = "qwen3:8b" }, Json),
            }, ct))
            {
                Assert.Contains("qwen3:8b", bindRes.RootElement.GetRawText(), StringComparison.Ordinal);
            }

            // Step 5: Kill & restart IntoChat.Kernel over the same INTOCHAT_HOME
            await kernel1.KillAsync(ct);
        }

        await using (var kernel2 = await KernelProcessHarness.StartAsync(
            new KernelProcessOptions
            {
                Home = durableHome,
                KeepHomeOnDispose = false,
                DisableLocalOllamaProbe = true,
                OtlpEndpoint = otlp.Endpoint,
                ExtraConfiguration = extraConfig,
            },
            ct))
        {
            await using var mcp2 = await CreateMcpClientAsync(kernel2, ct);

            using var readAfter = await CallToolJsonAsync(mcp2, "neurons_call", new Dictionary<string, object?>
            {
                ["contract"] = typeof(IModelRegistry).FullName,
                ["key"] = $"{kernel2.Scope}/{IModelRegistry.DefaultKey}",
                ["method"] = nameof(IModelRegistry.ReadAsync),
                ["arguments"] = "{}",
            }, ct);

            Assert.Contains("qwen3:8b", readAfter.RootElement.GetRawText(), StringComparison.Ordinal);
            Assert.True(readAfter.RootElement.GetProperty("manifests").GetArrayLength() >= 10);

            // Step 6: Zero console errors & zero OTLP errors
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
