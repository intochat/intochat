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

// A grant on a memory scope admits that scope's own knowledge store, and nothing more: not another scope's store, not deletes.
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

    [Fact]
    public async Task WithoutAMemoryGrantNeitherTheMemoryNorItsStoreIsReached()
    {
        await using var os = Os();
        await SeedAsOwner(os);

        using var agent = os.Edge.Enter(os.Edge.Agent(Owner, Brain));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, Alpha).Read());
        var store = os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", Alpha));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.GetGraphViewAsync(null, 0, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AMemoryGrantDoesNotReachAnotherMemorysStoreNorDeleteFromItsOwn()
    {
        await using var os = Os(MemoryGrant(Alpha));
        await SeedAsOwner(os);

        using var agent = os.Edge.Enter(os.Edge.Agent(Owner, Brain));
        var own = os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", Alpha));
        Assert.NotEmpty((await own.GetGraphViewAsync(null, 0, TestContext.Current.CancellationToken)).Nodes);
        var other = os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", Beta));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => other.GetGraphViewAsync(null, 0, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, Beta).Read());
        var baseline = os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", MemoryScopes.BrainSystemKey));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => baseline.GetGraphViewAsync(null, 0, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => own.DeleteNodeAsync("anything", TestContext.Current.CancellationToken));
    }

    // The rule as the call filter applies it: a Run grant on a memory scope, and a store call with no semantic types.
    [Theory]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.SemanticSearchAsync", true)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.RecordNodeAsync", true)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.AddMissingAsync", true)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.DeleteNodeAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha", "IKnowledgeStore.DeleteEdgeAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/beta", "IKnowledgeStore.GetAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory", "IKnowledgeStore.GetAsync", false)]
    [InlineData("ai.knowledge-store/other/memory/bots/alpha", "IKnowledgeStore.GetAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/alpha/x", "IKnowledgeStore.GetAsync", false)]
    [InlineData("ai.knowledge-store/owner/memory/bots/../bots/alpha", "IKnowledgeStore.GetAsync", false)]
    public void AMemoryGrantAdmitsOnlyItsOwnStoresReadsAndAdditiveWrites(string target, string operation, bool allowed)
    {
        var agent = IntoChat.OS.Tests.TestEdge.Authority.Agent(Owner, Brain);
        var member = new Member { PrincipalId = "owner", AccountId = "owner", BrainId = "owner", Role = MemberRole.Owner, DisplayName = "Owner" };
        var request = new CallRequest { TargetNeuron = target, Operation = operation, TargetScope = target.Split('/')[1] };
        var decision = GrantRules.Evaluate(agent, request, member, [MemoryGrant(Alpha)], PrincipalSet.For(agent), connectionBound: false);
        Assert.Equal(allowed, decision!.Allowed);
    }

    [Fact]
    public void EveryImpliedStoreOperationIsOnTheStoreContract()
    {
        var agent = IntoChat.OS.Tests.TestEdge.Authority.Agent(Owner, Brain);
        var member = new Member { PrincipalId = "owner", AccountId = "owner", BrainId = "owner", Role = MemberRole.Owner, DisplayName = "Owner" };
        string[] names =
        [
            nameof(IKnowledgeStore.GetAsync), nameof(IKnowledgeStore.QueryEdgesAsync), nameof(IKnowledgeStore.GetGraphViewAsync),
            nameof(IKnowledgeStore.SemanticSearchAsync), nameof(IKnowledgeStore.QueryGraphAsync), nameof(IKnowledgeStore.RecordNodeAsync),
            nameof(IKnowledgeStore.RecordEdgeAsync), nameof(IKnowledgeStore.AddMissingAsync),
        ];
        foreach (var name in names)
        {
            var request = new CallRequest { TargetNeuron = "ai.knowledge-store/owner/memory/bots/alpha", Operation = "IKnowledgeStore." + name, TargetScope = "owner" };
            Assert.True(GrantRules.Evaluate(agent, request, member, [MemoryGrant(Alpha)], PrincipalSet.For(agent), connectionBound: false)!.Allowed, name);
        }
    }
}
