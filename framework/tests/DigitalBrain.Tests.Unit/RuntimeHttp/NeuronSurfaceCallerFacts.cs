using System.Reflection;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;

namespace DigitalBrain.Runtime.Http.Tests.Unit;

public sealed class NeuronSurfaceCallerFacts
{
    [DefaultNeuronType("test.surface-owner")]
    public interface ISurfaceOwner { Task<string> Echo(); }

    [Internal, DefaultNeuronType("test.surface-internal")]
    public interface ISurfaceInternal { Task<string> Echo(); }

    [DefaultNeuronType("test.surface-person-only")]
    public interface ISurfacePersonOnly { [PersonOnly("Requires a present person.")] Task<string> Echo(); }

    [Public, DefaultNeuronType("test.surface-public")]
    public interface ISurfacePublic { Task<string> Echo(); }

    [Public, Shareable, DefaultNeuronType("test.surface-shareable")]
    public interface ISurfaceShareable { Task<string> Echo(); }

    private static NeuronSurface SurfaceOf(params Type[] contracts)
        => new(observer: new NeuronSurfaceFacts.ProbeObserver(contracts.Select(static type => new BrainType(
            type.FullName!, type.GetCustomAttribute<DefaultNeuronTypeAttribute>()!.Type, TypeKind.Neuron, "test", "", [], [])).ToArray()));

    private static readonly BrainId BrainA = new("a");
    private static readonly BrainId BrainB = new("b");

    [Fact]
    public async Task ForCallerAsync_AgentKeepsOwnerAndPublicContractsAndDropsInternalAndPersonOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        var surface = SurfaceOf(typeof(ISurfaceOwner), typeof(ISurfaceInternal), typeof(ISurfacePersonOnly), typeof(ISurfacePublic), typeof(ISurfaceShareable));
        var agent = EdgeAuthority.CreateInternal().Agent(new Actor.Person("p1", "acct_1"), BrainA);

        var derived = await surface.ForCallerAsync(agent, ct);

        Assert.Equal(
            [typeof(ISurfaceOwner).FullName!, typeof(ISurfacePublic).FullName!, typeof(ISurfaceShareable).FullName!],
            await derived.Contracts(ct));
    }

    [Fact]
    public async Task ForCallerAsync_OwnerPersonInPersonSeesPersonOnlyButStillNotInternal()
    {
        var ct = TestContext.Current.CancellationToken;
        var surface = SurfaceOf(typeof(ISurfaceOwner), typeof(ISurfaceInternal), typeof(ISurfacePersonOnly));
        var person = EdgeAuthority.CreateInternal().Person("p1", "acct_1", BrainA);

        var derived = await surface.ForCallerAsync(person, ct);

        Assert.Equal([typeof(ISurfaceOwner).FullName!, typeof(ISurfacePersonOnly).FullName!], await derived.Contracts(ct));
    }

    [Fact]
    public async Task ForCallerAsync_UsesTheCallersBrainAsTheTargetBrainForItsOwnSurface()
    {
        var ct = TestContext.Current.CancellationToken;
        var surface = SurfaceOf(typeof(ISurfaceOwner), typeof(ISurfacePublic), typeof(ISurfaceShareable), typeof(ISurfaceInternal));
        var agent = EdgeAuthority.CreateInternal().Agent(new Actor.Person("p2", "acct_2"), BrainB);

        var derived = await surface.ForCallerAsync(agent, ct);

        Assert.Equal(
            [typeof(ISurfaceOwner).FullName!, typeof(ISurfacePublic).FullName!, typeof(ISurfaceShareable).FullName!],
            await derived.Contracts(ct));
    }

    [Fact]
    public async Task ForCallerAsync_KernelSeesEveryContract()
    {
        var ct = TestContext.Current.CancellationToken;
        var surface = SurfaceOf(typeof(ISurfaceOwner), typeof(ISurfaceInternal), typeof(ISurfacePersonOnly));
        var kernel = EdgeAuthority.CreateInternal().Kernel(BrainA);

        var derived = await surface.ForCallerAsync(kernel, ct);

        Assert.Equal(
            [typeof(ISurfaceInternal).FullName!, typeof(ISurfaceOwner).FullName!, typeof(ISurfacePersonOnly).FullName!],
            await derived.Contracts(ct));
    }

    [Fact]
    public async Task ForCallerAsync_ContractFilterNarrowsTheDerivedSurface()
    {
        var ct = TestContext.Current.CancellationToken;
        var surface = SurfaceOf(typeof(ISurfaceOwner), typeof(ISurfacePublic), typeof(ISurfaceShareable));
        var agent = EdgeAuthority.CreateInternal().Agent(new Actor.Person("p1", "acct_1"), BrainA);

        var derived = await surface.ForCallerAsync(agent, static type => type == typeof(ISurfaceOwner), ct);

        Assert.Equal([typeof(ISurfaceOwner).FullName!], await derived.Contracts(ct));
    }

    [Fact]
    public async Task ForCallerAsync_IntersectsWithAnExistingRestriction()
    {
        var ct = TestContext.Current.CancellationToken;
        string[] names = [typeof(ISurfacePublic).FullName!];
        var surface = await SurfaceOf(typeof(ISurfaceOwner), typeof(ISurfacePublic)).Restrict(names, ct);
        var agent = EdgeAuthority.CreateInternal().Agent(new Actor.Person("p1", "acct_1"), BrainA);

        var derived = await surface.ForCallerAsync(agent, ct);

        Assert.Equal([typeof(ISurfacePublic).FullName!], await derived.Contracts(ct));
    }
}
