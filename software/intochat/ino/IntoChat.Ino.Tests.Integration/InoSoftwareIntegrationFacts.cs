using DigitalBrain;
using IntoChat.Ino;
using IntoChat.Software;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Ino.Tests.Integration;

public sealed class InoSoftwareIntegrationFacts
{
    [Fact]
    public async Task InoSoftwareBootsInOrleansTestClusterAndExecutesTurnPipeline()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<InoSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.OrleansTestCluster, harness.Mode);
        Assert.Equal(new BrainId("owner"), harness.Brain.Id);

        var services = new ServiceCollection();
        services.AddSoftware<InoSoftware, InoOptions, InoOptionsValidator>(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var pipeline = provider.GetRequiredService<ResonanceTurnPipeline>();
        var turn = await pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest(
                BrainId: harness.Brain.Id.Value,
                Prompt: "Summarize workspace status"),
            ct);

        Assert.Equal("Completed", turn.Receipt.OutcomeStatus);
        Assert.False(string.IsNullOrWhiteSpace(turn.ReplyText));
        Assert.Equal("ino-local-fallback", turn.ModelId);
    }
}
