using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Kernel;
using DigitalBrain.Modules;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Access;

public sealed class AccessGateFacts
{
    private static readonly BrainId Alice = new("alice");
    private static readonly NeuronId Target = new(Alice, "wallet", "default");

    [OwnerSurface]
    private sealed class DeclaredOwnerSurface;

    public interface IPublicContract
    {
        Task Touch();
    }

    public interface IPersonOnlyContract
    {
        [PersonOnly("Requires a present person.")]
        Task Mutate();
    }

    internal interface IInternalContract
    {
        Task Touch();
    }

    [Theory]
    [InlineData(typeof(IPublicContract))]
    [InlineData(typeof(IInternalContract))]
    public async Task AdmitRefusesACallWithNoCaller(Type contract)
    {
        var gate = new AccessGate(new FixedAmbient(null));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            async () => await gate.Admit(Target, Describe(contract), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AdmitReturnsTheStampedCaller()
    {
        var caller = EdgeAuthority.CreateInternal().Person("alice-user", "acct_1", Alice);
        var gate = new AccessGate(new FixedAmbient(caller));

        Assert.Same(caller, await gate.Admit(Target, Describe(typeof(IPublicContract)), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AdmitHearingRefusesACallerOfAnotherBrain()
    {
        var bob = EdgeAuthority.CreateInternal().Person("bob-user", "acct_2", new BrainId("bob"));
        var gate = new AccessGate(new FixedAmbient(bob));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await gate.AdmitHearing(Target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AdmitHearingRefusesACallWithNoCaller()
    {
        var gate = new AccessGate(new FixedAmbient(null));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await gate.AdmitHearing(Target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AdmitHearingAsksEveryStageAboutAReadOnlyHearOfThePublisher()
    {
        var caller = EdgeAuthority.CreateInternal().Person("alice-user", "acct_1", Alice);
        var stage = new RecordingStage();
        var gate = new AccessGate(new FixedAmbient(caller), admissionStages: () => [stage]);

        Assert.Same(caller, await gate.AdmitHearing(Target, TestContext.Current.CancellationToken));
        var (target, call) = Assert.Single(stage.Asked);
        Assert.Equal(Target, target);
        Assert.Equal(new AccessCall(typeof(Signal), "Hear", OperationAccess.Owner, ReadOnly: true), call);
    }

    [Fact]
    public async Task AdmitHearingRefusesWhenAStageRefuses()
    {
        var caller = EdgeAuthority.CreateInternal().Person("alice-user", "acct_1", Alice);
        var gate = new AccessGate(new FixedAmbient(caller), admissionStages: () => [new RecordingStage { Refuse = true }]);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await gate.AdmitHearing(Target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PersonOnlyAdmitsDirectPersonOwnerSurfacePersonAndKernel()
    {
        var ct = TestContext.Current.CancellationToken;
        var edge = EdgeAuthority.CreateInternal();
        var descriptor = Describe(typeof(IPersonOnlyContract), nameof(IPersonOnlyContract.Mutate), personOnly: true);

        var directPerson = edge.Person("alice", "acct_1", Alice);
        Assert.Same(directPerson, await new AccessGate(new FixedAmbient(directPerson)).Admit(Target, descriptor, ct));

        var ownerSurfacePerson = TestCallers.Hop(
            directPerson,
            new NeuronId(Alice, "screen", "default"),
            typeof(DeclaredOwnerSurface),
            inside: false);
        Assert.Same(ownerSurfacePerson, await new AccessGate(new FixedAmbient(ownerSurfacePerson)).Admit(Target, descriptor, ct));

        var kernel = edge.Kernel(Alice);
        Assert.Same(kernel, await new AccessGate(new FixedAmbient(kernel)).Admit(Target, descriptor, ct));

        var systemTarget = new NeuronId(BrainId.Kernel, "directory", "main");
        var sharedPersonOnly = Describe(typeof(IPersonOnlyContract), nameof(IPersonOnlyContract.Mutate), personOnly: true, access: OperationAccess.Shared);
        Assert.Same(directPerson, await new AccessGate(new FixedAmbient(directPerson)).Admit(systemTarget, sharedPersonOnly, ct));
    }

    [Theory]
    [MemberData(nameof(RejectedPersonOnlyCallers))]
    public async Task PersonOnlyRejectsNonPresentAndSyntheticCallers(string caseName, Caller caller)
    {
        _ = caseName;
        var descriptor = Describe(typeof(IPersonOnlyContract), nameof(IPersonOnlyContract.Mutate), personOnly: true);
        var gate = new AccessGate(new FixedAmbient(caller));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            async () => await gate.Admit(Target, descriptor, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OffersMutatingOperationsRequirePresentPersonOrHostNeuronAndRejectAgentAndApp()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var os = TestOS.Local(options => options.DefaultBrain = Alice);
        var alice = new Actor.Person("alice", "acct_1");
        var offersTarget = new NeuronId(Alice, "component.offers", DigitalBrain.Components.IOffers.DefaultKey);
        var sharedResource = new NeuronId(Alice, "wallet", "default");
        var offers = os.Get<DigitalBrain.Components.IOffers>(offersTarget);

        using (os.Edge.Enter(os.Edge.Person("alice", "acct_1", Alice)))
        {
            await offers.Offer(sharedResource, "bob", DigitalBrain.Components.Role.Viewer, ct);
            await offers.Revoke(sharedResource, "bob", ct);
            await offers.RevokeAll("bob", ct);
        }

        await AssertOffersDeniedAsync(os, os.Edge.Agent(alice, Alice), offers, sharedResource, ct);
        await AssertOffersDeniedAsync(os, os.Edge.App("notes", alice, Alice), offers, sharedResource, ct);
    }

    private static async Task AssertOffersDeniedAsync(
        TestOS os, Caller caller, DigitalBrain.Components.IOffers offers, NeuronId sharedResource, CancellationToken ct)
    {
        using (os.Edge.Enter(caller))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                async () => await offers.Offer(sharedResource, "bob", DigitalBrain.Components.Role.Viewer, ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                async () => await offers.Revoke(sharedResource, "bob", ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                async () => await offers.RevokeAll("bob", ct));
        }
    }

    [Fact]
    public void DeliveryCallerIsolatesReactionsFromSandboxAppPrincipals()
    {
        var edge = EdgeAuthority.CreateInternal();
        var alice = new Actor.Person("alice", "acct_1");
        var appCaller = edge.App("script.ino/ino-router", alice, Alice);
        var agentCaller = edge.Agent(alice, Alice, "conv-1");
        var syntheticAppPerson = edge.Person(AppPrincipal.Id("script.ino/ino-router"), "acct_1", Alice);
        var directPerson = edge.Person("alice", "acct_1", Alice);

        Assert.IsType<Actor.Scheduler>(DeliveryCaller.Of(appCaller, Alice).Actor);
        Assert.IsType<Actor.Scheduler>(DeliveryCaller.Of(agentCaller, Alice).Actor);
        Assert.IsType<Actor.Scheduler>(DeliveryCaller.Of(syntheticAppPerson, Alice).Actor);
        Assert.IsType<Actor.Person>(DeliveryCaller.Of(directPerson, Alice).Actor);
    }

    public static TheoryData<string, Caller> RejectedPersonOnlyCallers()
    {
        var edge = EdgeAuthority.CreateInternal();
        var alice = new Actor.Person("alice", "acct_1");
        var direct = edge.Person("alice", "acct_1", Alice);
        return new TheoryData<string, Caller>
        {
            { "agent", edge.Agent(alice, Alice) },
            { "app", edge.App("notes", alice, Alice) },
            { "reaction", direct.AsReaction() },
            { "relayed-person", edge.RelayedPerson("alice", "acct_1", Alice) },
            { "verified-remote-person", edge.VerifiedRemotePerson("alice", "acct_1", Alice) },
            { "in-conversation", edge.Person("alice", "acct_1", Alice, "conv-1") },
            { "in-conversation-stood-owner", TestCallers.Stand(edge.Person("alice", "acct_1", Alice, "conv-1"), Standing.Owner) },
            { "synthetic-app-principal", edge.Person(AppPrincipal.Id("foo"), "acct_1", Alice) },
            { "synthetic-app-principal-stood-owner", TestCallers.Stand(edge.Person(AppPrincipal.Id("foo"), "acct_1", Alice), Standing.Owner) },
        };
    }

    private sealed class RecordingStage : IAccessAdmissionStage
    {
        public List<(NeuronId Target, AccessCall Call)> Asked { get; } = [];

        public bool Refuse { get; init; }

        public ValueTask AdmitAsync(NeuronId target, AccessCall call, CancellationToken cancellationToken = default)
        {
            Asked.Add((target, call));
            return Refuse ? throw new UnauthorizedAccessException("refused") : ValueTask.CompletedTask;
        }
    }

    private static CallDescriptor Describe(Type contract, string methodName = "Touch", bool personOnly = false, OperationAccess access = OperationAccess.Owner)
        => new(methodName, 0, typeof(Task), static (_, _) => Task.FromResult<object?>(null))
        {
            Contract = contract,
            Method = contract.GetMethod(methodName)!,
            Access = access,
            PersonOnly = personOnly,
        };

    private sealed class FixedAmbient(Caller? current) : ICallerAmbient
    {
        public Caller? Current { get; } = current;
    }
}
