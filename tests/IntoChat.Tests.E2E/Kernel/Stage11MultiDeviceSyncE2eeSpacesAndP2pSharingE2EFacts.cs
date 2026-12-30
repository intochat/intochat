using System.Text;
using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage11MultiDeviceSyncE2eeSpacesAndP2pSharingE2EFacts
{
    [Fact]
    public async Task LiveKernelSpacesRoomSafeAiConsentPersistsAcrossSiloKillAndRestartWithZeroOtlpErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var durableHome = new TestHome();

        var extraConfig = new Dictionary<string, string?>
        {
            ["IntoChatOS:Edge:TrustLoopbackAgents"] = "true",
            ["IntoChatOS:Storage:UseInMemory"] = "true",
            ["IntoChatOS:Software:postgres:postgres:Enabled"] = "false",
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

            var initialSpaces = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
            }, ct);
            Assert.Contains("OpenMLS Epoch #1", initialSpaces, StringComparison.Ordinal);
            Assert.Contains("Revoke Room-Safe AI", initialSpaces, StringComparison.Ordinal);

            await PostScreenActAsync(kernel1, "spaces", ".", "spaces.ui.toggle-room-safe-ai", "{}", ct);

            var afterRevoke = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
            }, ct);
            Assert.Contains("OpenMLS Epoch #2", afterRevoke, StringComparison.Ordinal);
            Assert.Contains("Room-Safe AI · Revoked", afterRevoke, StringComparison.Ordinal);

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

            var afterRestart = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
            }, ct);
            Assert.Contains("OpenMLS Epoch #2", afterRestart, StringComparison.Ordinal);
            Assert.Contains("Room-Safe AI · Revoked", afterRestart, StringComparison.Ordinal);

            await PostScreenActAsync(kernel2, "spaces", ".", "spaces.ui.toggle-room-safe-ai", "{}", ct);

            var afterReadmit = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
            }, ct);
            Assert.Contains("OpenMLS Epoch #3", afterReadmit, StringComparison.Ordinal);
            Assert.Contains("Room Assistant · SharedRoomOnly", afterReadmit, StringComparison.Ordinal);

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

    private static async Task<string> CallToolAsync(
        McpClient client,
        string name,
        IReadOnlyDictionary<string, object?> args,
        CancellationToken ct)
    {
        var result = await client.CallToolAsync(name, args, cancellationToken: ct);
        var text = string.Join(
            Environment.NewLine,
            result.Content.OfType<TextContentBlock>().Select(static b => b.Text));
        Assert.False(result.IsError == true, $"MCP tool '{name}' returned error: {text}");
        return text;
    }

    private static async Task PostScreenActAsync(
        KernelProcessHarness kernel,
        string appId,
        string target,
        string signal,
        string argsJson,
        CancellationToken ct)
    {
        var payload = $$"""{"neuron":"{{kernel.Scope}}/apps/{{appId}}","target":"{{target}}","signal":"{{signal}}","args":{{argsJson}}}""";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/brains/{kernel.Scope}/act")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        using var resp = await kernel.Client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        Assert.True(resp.IsSuccessStatusCode, $"Screen act '{signal}' on '{appId}' failed with HTTP {(int)resp.StatusCode}: {body}");
    }
}
