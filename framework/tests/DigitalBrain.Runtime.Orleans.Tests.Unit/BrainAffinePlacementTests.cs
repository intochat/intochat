using System.Net;
using DigitalBrain.Runtime.Orleans.Placement;
using Orleans.Runtime;
using Orleans.Runtime.Placement;
using Xunit;

namespace DigitalBrain.Runtime.Orleans.Tests.Unit;

public sealed class BrainAffinePlacementTests
{
    [Fact]
    public async Task OnAddActivation_CoLocatesAllNeuronsAndFieldGrainOfSameBrain()
    {
        var director = new BrainAffinePlacementDirector();
        var silos = CreateSilos(5);
        var context = new StubPlacementContext(silos);
        var strategy = new BrainAffinePlacementStrategy();

        var fieldTarget = CreateTarget("brain-alpha");
        var neuronOne = CreateTarget("brain-alpha/cortex/planner");
        var neuronTwo = CreateTarget("brain-alpha/memory/hippocampus");
        var neuronThree = CreateTarget("brain-alpha/motor/responder");

        var fieldSilo = await director.OnAddActivation(strategy, fieldTarget, context);
        var siloOne = await director.OnAddActivation(strategy, neuronOne, context);
        var siloTwo = await director.OnAddActivation(strategy, neuronTwo, context);
        var siloThree = await director.OnAddActivation(strategy, neuronThree, context);

        Assert.Equal(fieldSilo, siloOne);
        Assert.Equal(fieldSilo, siloTwo);
        Assert.Equal(fieldSilo, siloThree);
    }

    [Fact]
    public void BrainOf_ExtractsBrainPrefixFromCompoundAndBareKeys()
    {
        Assert.Equal("brain-alpha", BrainAffinePlacementDirector.BrainOf("brain-alpha/cortex/n1"));
        Assert.Equal("brain-alpha", BrainAffinePlacementDirector.BrainOf("brain-alpha"));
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
