using Orleans;
using Orleans.TestingHost;
using Xunit;

namespace IntoChat.OS.Tests.Integration.Runtime;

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
    [Fact]
    public async Task OfficialTestCluster_ActivatesAndPersistsGrainStateInProcess()
    {
        var builder = new TestClusterBuilder();
        await using var cluster = builder.Build();
        await cluster.DeployAsync(TestContext.Current.CancellationToken);

        var grain = cluster.GrainFactory.GetGrain<IPilotCounterGrain>("pilot-1");
        Assert.Equal(1, await grain.IncrementAsync());
        Assert.Equal(2, await grain.IncrementAsync());
    }
}
