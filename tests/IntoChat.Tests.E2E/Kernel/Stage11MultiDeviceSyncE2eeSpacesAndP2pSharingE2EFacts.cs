using IntoChat.Tests.Support;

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

            var initialSpaces = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
            }, ct);
            Assert.Contains("OpenMLS Epoch #1", initialSpaces, StringComparison.Ordinal);
            Assert.Contains("Revoke Room-Safe AI", initialSpaces, StringComparison.Ordinal);

            await kernel1.PostScreenActAsync("spaces", ".", "spaces.ui.toggle-room-safe-ai", "{}", ct);

            var afterRevoke = await mcp1.CallToolTextAsync("screen_read", new Dictionary<string, object?>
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
            await using var mcp2 = await kernel2.CreateMcpClientAsync(ct: ct);

            var afterRestart = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
            }, ct);
            Assert.Contains("OpenMLS Epoch #2", afterRestart, StringComparison.Ordinal);
            Assert.Contains("Room-Safe AI · Revoked", afterRestart, StringComparison.Ordinal);

            await kernel2.PostScreenActAsync("spaces", ".", "spaces.ui.toggle-room-safe-ai", "{}", ct);

            var afterReadmit = await mcp2.CallToolTextAsync("screen_read", new Dictionary<string, object?>
            {
                ["appId"] = "spaces",
            }, ct);
            Assert.Contains("OpenMLS Epoch #3", afterReadmit, StringComparison.Ordinal);
            Assert.Contains("Room Assistant · SharedRoomOnly", afterReadmit, StringComparison.Ordinal);

            kernel2.AssertZeroConsoleErrors();
        }

        otlp.AssertZeroErrors(includeClientSpans: false);
    }
}
