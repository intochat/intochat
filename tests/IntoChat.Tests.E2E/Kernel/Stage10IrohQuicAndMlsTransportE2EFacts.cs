using IntoChat.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.E2E.Kernel;

public sealed class Stage10IrohQuicAndMlsTransportE2EFacts
{
    [Fact]
    public async Task LiveKernelMeshScreenSurvivesRestartWithZeroOtlpErrors()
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
            var meshView = await CallToolAsync(mcp1, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "mesh",
            }, ct);
            Assert.Contains("Mesh", meshView, StringComparison.OrdinalIgnoreCase);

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
            var meshView2 = await CallToolAsync(mcp2, "screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "mesh",
            }, ct);
            Assert.Contains("Mesh", meshView2, StringComparison.OrdinalIgnoreCase);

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
}
