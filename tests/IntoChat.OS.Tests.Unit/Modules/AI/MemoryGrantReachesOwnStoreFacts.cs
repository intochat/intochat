using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using IntoChat.OS.Modules.Identity.Grants;
using IntoChat.OS.Tests.Support.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

// A grant on a memory scope admits that scope's own knowledge store only for the calls the memory makes there on the caller's
// behalf, and nothing more: not a direct call to the store, not another scope's store, not deletes.
public sealed class MemoryGrantReachesOwnStoreFacts
{
    private const string Alpha = "memory/bots/alpha";
    private const string Beta = "memory/bots/beta";
    private static readonly BrainId Brain = new("owner");
    private static readonly Actor.Person Owner = new("owner", "owner");

    private static Grant MemoryGrant(string scope)
        => Grant.Tuple("brain:owner", "app:" + CallerApps.Assistant, $"ai.memory/owner/{scope}", GrantRelations.Run);

    private static TestOS Os(params Grant[] grants)
    {
        TestOS? os = null;
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(_ => os!.Callers);
        var fakes = new FakeSet().Grants(grants);
        fakes.Apply(services);
        var root = services.BuildServiceProvider();
        os = TestOS.Local(options => options.Services = root).Register(typeof(AIModule).Assembly);
        return os;
    }

    private static IMemory Memory(TestOS os, string scope) => os.Get<IMemory>(new NeuronId(Brain, "ai.memory", scope));

    private static async Task SeedAsOwner(TestOS os)
    {
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        await Memory(os, Alpha).RememberFact("animal", "The narwhal lives here.");
        await Memory(os, Beta).RememberFact("animal", "The axolotl lives here.");
    }

    [Fact]
    public async Task AMemoryGrantAloneRecallsTheGraph()
    {
        await using var os = Os(MemoryGrant(Alpha));
        await SeedAsOwner(os);

        using var agent = os.Edge.Enter(os.Edge.Agent(Owner, Brain));
        var snapshot = await Memory(os, Alpha).Read();
        Assert.Contains(snapshot.Facts, fact => fact.Text.Contains("narwhal", StringComparison.Ordinal));
        var hits = await Memory(os, Alpha).Recall("narwhal");
        Assert.Contains(hits, hit => hit.Text.Contains("narwhal", StringComparison.Ordinal));
        await Memory(os, Alpha).RememberFact("animal", "The okapi lives here.");
        Assert.Contains((await Memory(os, Alpha).Read()).Facts, fact => fact.Text.Contains("okapi", StringComparison.Ordinal));
    }

    // A brain that records no assistant grant at all runs the agent on the shipped assistant grants (ShippedGrants.ForAssistant),
    // which reach every memory; once the brain records one, only what it records is reached.
    [Fact]
    public async Task ABrainWithNoAssistantGrantRunsTheAgentOnTheShippedOnes()
    {
        await using var os = Os();
        await SeedAsOwner(os);

        using var agent = os.Edge.Enter(os.Edge.Agent(Owner, Brain));
        Assert.Contains((await Memory(os, Alpha).Read()).Facts, fact => fact.Text.Contains("narwhal", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutAMemoryGrantNeitherTheMemoryNorItsStoreIsReached()
    {
        await using var os = Os(MemoryGrant(Beta));
        await SeedAsOwner(os);

        using var agent = os.Edge.Enter(os.Edge.Agent(Owner, Brain));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, Alpha).Read());
        var store = os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", Alpha));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.GetGraphViewAsync(null, 0, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AMemoryGrantDoesNotLetTheCallerCallItsStoreDirectly()
    {
        await using var os = Os(MemoryGrant(Alpha));
        await SeedAsOwner(os);

        using var agent = os.Edge.Enter(os.Edge.Agent(Owner, Brain));
        var own = os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", Alpha));
        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => own.GetGraphViewAsync(null, 0, ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => own.RecordNodeAsync(new KnowledgeNode("fact:1", "The narwhal is gone.", "fact", new Dictionary<string, string>()), ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => own.DeleteNodeAsync("anything", ct));
        Assert.Contains((await Memory(os, Alpha).Read()).Facts, fact => fact.Text.Contains("narwhal", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AMemoryGrantDoesNotReachAnotherMemorysStore()
    {
        await using var os = Os(MemoryGrant(Alpha));
        await SeedAsOwner(os);

        using var agent = os.Edge.Enter(os.Edge.Agent(Owner, Brain));
        var ct = TestContext.Current.CancellationToken;
        var other = os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", Beta));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => other.GetGraphViewAsync(null, 0, ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, Beta).Read());
        var baseline = os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", MemoryScopes.BrainSystemKey));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => baseline.GetGraphViewAsync(null, 0, ct));
    }

    private static readonly Member OwnerMember = new() { PrincipalId = "owner", AccountId = "owner", BrainId = "owner", Role = MemberRole.Owner, DisplayName = "Owner" };

    // The caller as the runtime stamps a hop: the same agent, with the sending neuron as Via and Inside set by the kernel.
    private static Caller Hop(Caller caller, NeuronId? via, bool inside)
        => (Caller)typeof(Caller).GetMethod("Hop", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(caller, [via, inside, null])!;

    private static bool Admits(string target, string operation, NeuronId? via, bool inside = true)
    {
        var agent = IntoChat.OS.Tests.TestEdge.Authority.Agent(Owner, Brain);
        var caller = via is null && !inside ? agent : Hop(agent, via, inside);
        var request = new CallRequest { TargetNeuron = target, Operation = operation, TargetScope = target.Split('/')[1] };
        return GrantRules.Evaluate(caller, request, OwnerMember, [MemoryGrant(Alpha)], PrincipalSet.For(agent), connectionBound: false)!.Allowed;
    }

    private static NeuronId MemoryHop(string scope) => new(Brain, "ai.memory", scope);

    // The rule as the call filter applies it: a Run grant on a memory scope, and a store call the memory makes, with no semantic types.
    [Theory]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.SemanticSearchAsync", true)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.RecordNodeAsync", true)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.AddMissingAsync", true)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "ai.knowledge-store.RecordEdgeAsync", true)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.DeleteNodeAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.DeleteEdgeAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IOtherStore.GetAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "GetAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/beta", "IKnowledgeStore.GetAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory", "IKnowledgeStore.GetAsync", false)]
    [InlineData("ai.knowledge-store/other/memory/bots/alpha", "IKnowledgeStore.GetAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha/x", "IKnowledgeStore.GetAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/../bots/alpha", "IKnowledgeStore.GetAsync", false)]
    public void AMemoryGrantAdmitsOnlyItsOwnStoresReadsAndAdditiveWritesThroughTheMemory(string target, string operation, bool allowed)
        => Assert.Equal(allowed, Admits(target, operation, MemoryHop(Alpha)));

    [Theory]
    [InlineData("IKnowledgeStore.GetAsync")]
    [InlineData("IKnowledgeStore.RecordNodeAsync")]
    [InlineData("IKnowledgeStore.RecordEdgeAsync")]
    public void AMemoryGrantAdmitsNoStoreCallThatDidNotComeThroughThatMemory(string operation)
    {
        const string own = "ai.knowledge-store/owner/memory/bots/alpha";
        Assert.False(Admits(own, operation, via: null, inside: false));
        Assert.False(Admits(own, operation, via: null, inside: true));
        Assert.False(Admits(own, operation, MemoryHop(Alpha), inside: false));
        Assert.False(Admits(own, operation, MemoryHop(Beta)));
        Assert.False(Admits(own, operation, new NeuronId(new BrainId("other"), "ai.memory", Alpha)));
        Assert.False(Admits(own, operation, new NeuronId(Brain, "app.ino", Alpha)));
        Assert.False(Admits(own, operation, new NeuronId(Brain, "ai.knowledge-store", Alpha)));
    }

    [Fact]
    public void EveryImpliedStoreOperationIsAMethodOfTheStoreContract()
    {
        var methods = typeof(IKnowledgeStore).GetMethods().Select(method => method.Name).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(GrantRules.OwnStoreOperations);
        foreach (var name in GrantRules.OwnStoreOperations)
        {
            Assert.Contains(name, methods);
            Assert.True(Admits("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore." + name, MemoryHop(Alpha)), name);
        }
    }
}
