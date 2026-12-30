using IntoChat.Tests.Support;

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
            await using var mcp1 = await kernel1.CreateMcpClientAsync(ct: ct);
            var meshView = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?>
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
            await using var mcp2 = await kernel2.CreateMcpClientAsync(ct: ct);
            var meshView2 = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "mesh",
            }, ct);
            Assert.Contains("Mesh", meshView2, StringComparison.OrdinalIgnoreCase);

            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }
}
