using System.Reflection;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Modules;

namespace DigitalBrain.Tests.Unit.Access;

public sealed class AccessQueryFacts
{
    private static readonly BrainId Alice = new("alice");
    private static readonly BrainId Bob = new("bob");
    private static readonly NeuronId AliceTarget = new(Alice, "wallet", "default");
    private static readonly NeuronId BobTarget = new(Bob, "wallet", "default");

    public interface IOwnerContract
    {
        Task Touch();
    }

    [Public]
    public interface IPublicContract
    {
        Task Touch();
    }

    [Shared]
    public interface ISharedContract
    {
        Task Touch();
    }

    [Internal]
    public interface IInternalContract
    {
        Task Touch();
    }

    [PerAccount]
    public interface IPerAccountContract
    {
        Task Touch();
    }

    public interface IPersonOnlyMethodContract
    {
        [PersonOnly("Requires a present person.")]
        Task Mutate();

        Task Touch();
    }

    [PersonOnly]
    public interface IPersonOnlyContract
    {
        Task Mutate();
    }

    [Shareable]
    public interface IShareablePublicContract
    {
        [Public]
        Task Touch();
    }

    [Shareable]
    public interface IShareableSharedContract
    {
        [Shared]
        Task Touch();
    }

    public interface IBaseSharedContract
    {
        [Shared]
        Task Touch();
    }

    [Shareable]
    public interface IDerivedSharedContract : IBaseSharedContract
    {
        [Shared]
        Task Own();
    }

    private static MethodInfo Method(Type type, string name = nameof(IOwnerContract.Touch))
        => type.GetMethod(name) ?? throw new InvalidOperationException($"{type.Name}.{name} is missing.");

    private static Caller[] SameBrainCallers(BrainId brain)
    {
        var edge = EdgeAuthority.CreateInternal();
        var person = new Actor.Person("p1", "acct_1");
        return
        [
            edge.Person("p1", "acct_1", brain),
            edge.Agent(person, brain),
            edge.App("app1", person, brain),
            edge.Guest("guest-p", "acct_g", brain),
            edge.Module("mod1", brain),
            edge.Scheduler(brain),
            edge.Kernel(brain),
        ];
    }

    [Fact]
    public void EverySameBrainActorMayCallAnOwnerContractOperation()
    {
        var contract = typeof(IOwnerContract);
        var method = Method(contract);

        foreach (var caller in SameBrainCallers(Alice))
        {
            Assert.True(AccessQuery.CanCall(caller, AliceTarget, contract, method), $"{caller.Actor.GetType().Name} should call an owner contract.");
        }
    }

    [Fact]
    public void SameBrainActorsExceptKernelAreDeniedInternalOperations()
    {
        var contract = typeof(IInternalContract);
        var method = Method(contract);
        var edge = EdgeAuthority.CreateInternal();
        var person = new Actor.Person("p1", "acct_1");

        Caller[] denied =
        [
            edge.Person("p1", "acct_1", Alice),
            edge.Agent(person, Alice),
            edge.App("app1", person, Alice),
            edge.Guest("guest-p", "acct_g", Alice),
            edge.Scheduler(Alice),
        ];
        foreach (var caller in denied)
        {
            Assert.False(AccessQuery.CanCall(caller, AliceTarget, contract, method), $"{caller.Actor.GetType().Name} should not call an [Internal] contract.");
        }

        Assert.True(AccessQuery.CanCall(edge.Module("mod1", Alice), AliceTarget, contract, method));
        Assert.True(AccessQuery.CanCall(edge.Kernel(Alice), AliceTarget, contract, method));
        Assert.True(AccessQuery.CanCall(edge.Person("p1", "acct_1", Alice).Hop(null, inside: true), AliceTarget, contract, method));
    }

    [Fact]
    public void InternalAccessOnTheInterfaceOrAMethodDeniesAgentsAndApps()
    {
        var edge = EdgeAuthority.CreateInternal();
        var person = new Actor.Person("p1", "acct_1");
        var agent = edge.Agent(person, Alice);
        var app = edge.App("app1", person, Alice);

        Assert.False(AccessQuery.CanCall(agent, AliceTarget, typeof(IInternalContract), Method(typeof(IInternalContract))));
        Assert.False(AccessQuery.CanCall(app, AliceTarget, typeof(IInternalContract), Method(typeof(IInternalContract))));

        var perAccount = typeof(IPerAccountContract);
        Assert.False(AccessQuery.CanCall(agent, AliceTarget, perAccount, Method(perAccount)));
        Assert.True(AccessQuery.CanCall(edge.Module("mod1", Alice), AliceTarget, perAccount, Method(perAccount)));
    }

    [Fact]
    public void PersonOnlyMethodsAndContractsRejectAgentAppAndGuestCallers()
    {
        var edge = EdgeAuthority.CreateInternal();
        var person = new Actor.Person("p1", "acct_1");
        var directPerson = edge.Person("p1", "acct_1", Alice);

        foreach (var contract in new[] { typeof(IPersonOnlyMethodContract), typeof(IPersonOnlyContract) })
        {
            var mutate = Method(contract, nameof(IPersonOnlyMethodContract.Mutate));
            Assert.True(AccessQuery.CanCall(directPerson, AliceTarget, contract, mutate));
            Assert.True(AccessQuery.CanCall(edge.Kernel(Alice), AliceTarget, contract, mutate));
            Assert.False(AccessQuery.CanCall(edge.Agent(person, Alice), AliceTarget, contract, mutate));
            Assert.False(AccessQuery.CanCall(edge.App("app1", person, Alice), AliceTarget, contract, mutate));
            Assert.False(AccessQuery.CanCall(edge.Guest("guest-p", "acct_g", Alice), AliceTarget, contract, mutate));
            Assert.False(AccessQuery.CanCall(edge.Scheduler(Alice), AliceTarget, contract, mutate));
        }

        // Only the person-only member is gated; the other method keeps its normal access.
        var methodContract = typeof(IPersonOnlyMethodContract);
        Assert.True(AccessQuery.CanCall(edge.Agent(person, Alice), AliceTarget, methodContract, Method(methodContract, nameof(IPersonOnlyMethodContract.Touch))));
    }

    [Fact]
    public void PublicAndSharedContractsCrossBrainsOnlyWhenTheInterfaceIsShareable()
    {
        var edge = EdgeAuthority.CreateInternal();
        var bobAgent = edge.Agent(new Actor.Person("bob-p", "acct_b"), Bob);

        // Public/Shared on a non-[Shareable] interface: AccessPolicy allows the access level, the wall refuses the cross-brain call.
        foreach (var contract in new[] { typeof(IPublicContract), typeof(ISharedContract) })
        {
            Assert.False(AccessQuery.CanCall(bobAgent, AliceTarget, contract, Method(contract)));
            Assert.True(AccessQuery.CanCall(bobAgent, BobTarget, contract, Method(contract)));
        }

        // [Shareable] Public/Shared crosses to a foreign brain for an agent.
        var shareablePublic = typeof(IShareablePublicContract);
        Assert.True(AccessQuery.CanCall(bobAgent, AliceTarget, shareablePublic, Method(shareablePublic)));
        var shareableShared = typeof(IShareableSharedContract);
        Assert.True(AccessQuery.CanCall(bobAgent, AliceTarget, shareableShared, Method(shareableShared)));

        // A foreign caller still cannot call an owner contract across brains.
        Assert.False(AccessQuery.CanCall(bobAgent, AliceTarget, typeof(IOwnerContract), Method(typeof(IOwnerContract))));
    }

    [Fact]
    public void ShareableMethodInheritedFromANonShareableBaseDoesNotCrossBrains()
    {
        var edge = EdgeAuthority.CreateInternal();
        var bobAgent = edge.Agent(new Actor.Person("bob-p", "acct_b"), Bob);
        var derived = typeof(IDerivedSharedContract);

        // Own method declared on the [Shareable] interface crosses.
        Assert.True(AccessQuery.CanCall(bobAgent, AliceTarget, derived, Method(derived, nameof(IDerivedSharedContract.Own))));

        // Inherited [Shared] method whose declaring interface is not [Shareable] does not cross, matching AccessGate.EnsureCrossBrainWall.
        var inherited = typeof(IDerivedSharedContract).GetMethod(nameof(IBaseSharedContract.Touch), BindingFlags.Instance | BindingFlags.Public)!;
        Assert.Equal(typeof(IBaseSharedContract), inherited.DeclaringType);
        Assert.False(AccessQuery.CanCall(bobAgent, AliceTarget, derived, inherited));
    }

    [Fact]
    public void KernelAndSystemTargetsKeepTheGateExemptions()
    {
        var contract = typeof(IPublicContract);
        var method = Method(contract);
        var kernel = EdgeAuthority.CreateInternal().Kernel(Alice);
        var bobPerson = EdgeAuthority.CreateInternal().Person("bob-p", "acct_b", Bob);

        Assert.True(AccessQuery.CanCall(kernel, BobTarget, contract, method));
        Assert.True(AccessQuery.CanCall(kernel, AliceTarget, typeof(IInternalContract), Method(typeof(IInternalContract))));

        var systemTarget = new NeuronId(BrainId.Kernel, "directory", "main");
        Assert.True(AccessQuery.CanCall(bobPerson, systemTarget, contract, method));
        Assert.False(AccessQuery.CanCall(bobPerson, systemTarget, typeof(IInternalContract), Method(typeof(IInternalContract))));
    }
}
