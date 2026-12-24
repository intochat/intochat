using Orleans.TestingHost;

namespace IntoChat.Tests.Integration.Runtime;

public interface IPilotCounterGrain : IGrainWithStringKey
{
    Task<int> IncrementAsync();
}

public sealed class PilotCounterGrain : Grain, IPilotCounterGrain
{
    private int _count;

    public Task<int> IncrementAsync() => Task.FromResult(++_count);
}

public sealed class OrleansTestClusterPilotFacts
{
    private sealed class PilotSoftware : IntoChat.Software.ISoftware
    {
        public static IntoChat.Software.SoftwareDescriptor Descriptor { get; } = new(new IntoChat.Software.SoftwareId("test", "pilot"), "1.0.0");
    }

    [Fact]
    public async Task OfficialTestCluster_ActivatesAndPersistsGrainStateInProcess()
    {
        var builder = new TestClusterBuilder();
        _ = builder.AddSiloBuilderConfigurator<IntoChat.Testing.SoftwareSiloConfigurator<PilotSoftware>>();
        await using var cluster = builder.Build();
        await cluster.DeployAsync(TestContext.Current.CancellationToken);

        var grain = cluster.GrainFactory.GetGrain<IPilotCounterGrain>("pilot-1");
        Assert.Equal(1, await grain.IncrementAsync());
        Assert.Equal(2, await grain.IncrementAsync());
    }
}
