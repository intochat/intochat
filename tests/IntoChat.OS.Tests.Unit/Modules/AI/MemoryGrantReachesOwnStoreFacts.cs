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

// First-party agents in the same brain recall and write memory; external Actor.App callers require explicit owner grants
// on the memory scope and cannot reach knowledge stores without grants.
public sealed class MemoryGrantReachesOwnStoreFacts
{
    private const string Alpha = "memory/bots/alpha";
    private const string Beta = "memory/bots/beta";
    private static readonly BrainId Brain = new("owner");
    private static readonly Actor.Person Owner = new("owner", "owner");
    private static readonly Member OwnerMember = new() { PrincipalId = "owner", AccountId = "owner", BrainId = "owner", Role = MemberRole.Owner, DisplayName = "Owner" };

    private static Grant AppGrant(string appKey, string target)
        => Grant.Tuple("brain:owner", "app:" + appKey, target, GrantRelations.Run);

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
    public async Task FirstPartyAgentInOwnBrainRecallsAndWritesMemory()
    {
        await using var os = Os();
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
    public async Task AnAppRequiresAGrantForMemoryAndCannotReachPersonalMemoryWithoutOne()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<IVectorMemoryIndex>(new LocalHybridVectorMemoryIndex());
        TestOS? os = null;
        services.AddSingleton(_ => os!.Callers);
        new FakeSet().Grants(AppGrant("reader", $"ai.memory/owner/{Alpha}")).Apply(services);
        await using var host = TestOS.Local(options => options.Services = services.BuildServiceProvider()).Register(typeof(AIModule).Assembly);
        os = host;
        await SeedAsOwner(os);

        using (os.Edge.Enter(os.Edge.App("reader", Owner, Brain)))
        {
            var snapshot = await Memory(os, Alpha).Read();
            Assert.NotNull(snapshot);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, Beta).Read());
            var personalMemory = os.Get<IPersonalMemory>(new NeuronId(Brain, "ai.personal-memory", IPersonalMemory.DefaultKey));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => personalMemory.Search(new PersonalMemorySearchRequest("narwhal"), TestContext.Current.CancellationToken));
        }

        using (os.Edge.Enter(os.Edge.App("stranger", Owner, Brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, Alpha).Read());
        }
    }

    [Theory]
    [InlineData($"ai.memory/owner/{Alpha}", true)]
    [InlineData($"ai.memory/owner/{Beta}", false)]
    [InlineData("ai.personal-memory/owner/main", false)]
    [InlineData($"ai.memory/other/{Alpha}", false)]
    public void CapabilityPolicyEvaluatesAppGrantsForMemoryAndStoreTargets(string target, bool expectedAllowed)
    {
        var app = IntoChat.OS.Tests.TestEdge.Authority.App("reader", Owner, Brain);
        var scope = target.Split('/')[1];
        var request = new CallRequest { TargetNeuron = target, Operation = "IMemory.Read", TargetScope = scope };
        var grants = new[] { AppGrant("reader", $"ai.memory/owner/{Alpha}") };

        var decision = CapabilityGrantPolicy.Evaluate(app, request, OwnerMember, grants);
        Assert.NotNull(decision);
        Assert.Equal(expectedAllowed, decision!.Allowed);
    }
}
