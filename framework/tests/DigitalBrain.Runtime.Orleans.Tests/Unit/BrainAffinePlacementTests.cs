using System.Net;
using DigitalBrain.Runtime.Orleans.Placement;
using Orleans.Runtime.Placement;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

public sealed class BrainAffinePlacementTests
{
    [Fact]
    public async Task OnAddActivationCoLocatesAllNeuronsBrainGraphGrainAndSignalTopicGrainOfSameBrain()
    {
        var director = new BrainAffinePlacementDirector();
        var silos = CreateSilos(5);
        var context = new StubPlacementContext(silos);
        var strategy = new BrainAffinePlacementStrategy();

        var graphSilo = await director.OnAddActivation(strategy, CreateTarget("brain-alpha"), context);
        var topicSilo = await director.OnAddActivation(strategy, CreateTarget("brain-alpha:test.sig@1"), context);
        var siloOne = await director.OnAddActivation(strategy, CreateTarget("brain-alpha/cortex/planner"), context);
        var siloTwo = await director.OnAddActivation(strategy, CreateTarget("brain-alpha/memory/hippocampus"), context);
        var siloThree = await director.OnAddActivation(strategy, CreateTarget("brain-alpha/motor/responder"), context);

        Assert.Equal(graphSilo, topicSilo);
        Assert.Equal(graphSilo, siloOne);
        Assert.Equal(graphSilo, siloTwo);
        Assert.Equal(graphSilo, siloThree);
    }

    [Fact]
    public void BrainOfExtractsBrainPrefixFromSlashColonAndBareKeys()
    {
        Assert.Equal("brain-alpha", BrainAffinePlacementDirector.BrainOf("brain-alpha/cortex/n1"));
        Assert.Equal("brain-alpha", BrainAffinePlacementDirector.BrainOf("brain-alpha:test.sig@1"));
        Assert.Equal("brain-alpha", BrainAffinePlacementDirector.BrainOf("brain-alpha"));
    }

    [Fact]
    public async Task OnAddActivationEmptySilosThrowsOrleansException()
    {
        var director = new BrainAffinePlacementDirector();
        var context = new StubPlacementContext([]);
        _ = await Assert.ThrowsAsync<OrleansException>(() =>
            director.OnAddActivation(new BrainAffinePlacementStrategy(), CreateTarget("brain-alpha"), context));
    }

    [Fact]
    public async Task OnAddActivationSingleSiloReturnsFastPath()
    {
        var director = new BrainAffinePlacementDirector();
        var silos = CreateSilos(1);
        var selected = await director.OnAddActivation(new BrainAffinePlacementStrategy(), CreateTarget("brain-alpha"), new StubPlacementContext(silos));
        Assert.Equal(silos[0], selected);
    }

    private static SiloAddress[] CreateSilos(int count)
    {
        var silos = new SiloAddress[count];
        for (var i = 0; i < count; i++)
        {
            silos[i] = SiloAddress.New(new IPEndPoint(IPAddress.Loopback, 11111 + i), 1);
        }

        return silos;
    }

    private static PlacementTarget CreateTarget(string key)
        => new(
            GrainId.Create("neuron", key),
            new Dictionary<string, object>(),
            GrainInterfaceType.Create("INeuronActivationGrain"),
            0);

    private sealed class StubPlacementContext(SiloAddress[] silos) : IPlacementContext
    {
        public SiloAddress LocalSilo => silos[0];
        public SiloStatus LocalSiloStatus => SiloStatus.Active;
        public SiloAddress[] GetCompatibleSilos(PlacementTarget target) => silos;
        public IReadOnlyDictionary<ushort, SiloAddress[]> GetCompatibleSilosWithVersions(PlacementTarget target)
            => new Dictionary<ushort, SiloAddress[]> { [0] = silos };
    }
}
