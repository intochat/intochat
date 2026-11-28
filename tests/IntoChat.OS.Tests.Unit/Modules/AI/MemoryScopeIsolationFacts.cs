using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.AgentApp;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

// The four-scope visibility lattice: each scope reads itself, overlays and squads also read the baseline, and nothing else leaks.
public sealed class MemoryScopeIsolationFacts
{
    private static readonly BrainId Brain = new("owner");

    private static readonly (string Scope, string Token)[] Seeds =
    [
        (MemoryScopes.BrainSystemKey, "quokka"),
        (MemoryScopes.AgentOverlayFor("alpha"), "narwhal"),
        (MemoryScopes.AgentOverlayFor("beta"), "axolotl"),
        (MemoryScopes.SquadSharedFor("squad-one"), "pangolin"),
        (MemoryScopes.AppMemoryFor("weather"), "capybara"),
    ];

    private static TestOS Os()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .BuildServiceProvider();
        return TestOS.Local(options => options.Services = services).Register(typeof(AIModule).Assembly);
    }

    private static IMemory Memory(TestOS os, string scope) => os.Get<IMemory>(new NeuronId(Brain, "ai.memory", scope));

    [Fact]
    public void TheLatticeReadsItselfAndOnlyTheBaselineAbove()
    {
        Assert.Equal(["memory"], MemoryScopes.ReadLattice("memory"));
        Assert.Equal(["memory/bots/alpha", "memory"], MemoryScopes.ReadLattice("memory/bots/alpha"));
        Assert.Equal(["memory/squads/squad-one", "memory"], MemoryScopes.ReadLattice("memory/squads/squad-one"));
        Assert.Equal(["memory/apps/weather"], MemoryScopes.ReadLattice("memory/apps/weather"));

        Assert.False(MemoryScopes.CanRead("memory", "memory/bots/alpha"));
        Assert.False(MemoryScopes.CanRead("memory/bots/alpha", "memory/bots/beta"));
        Assert.False(MemoryScopes.CanRead("memory/bots/alpha", "memory/squads/squad-one"));
        Assert.False(MemoryScopes.CanRead("memory/apps/weather", "memory"));
        Assert.True(MemoryScopes.CanRead("memory/bots/alpha", "memory"));

        Assert.True(MemoryScopes.IsAgentAssignable("memory/bots/alpha"));
        Assert.True(MemoryScopes.IsAgentAssignable("memory/apps/weather"));
        Assert.False(MemoryScopes.IsAgentAssignable("memory"));
        Assert.False(MemoryScopes.IsAgentAssignable("memory/squads/squad-one"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" memory")]
    [InlineData("memory/")]
    [InlineData("memory/bots/")]
    [InlineData("memory/bots/../memory")]
    [InlineData("memory/bots/alpha/notes")]
    [InlineData("memory/bots/Alpha")]
    [InlineData("memory/squads/a/b")]
    [InlineData("memory/squads/..")]
    [InlineData("memory/apps/")]
    [InlineData("memory/other/x")]
    [InlineData("secrets/master-key")]
    public void MalformedScopeKeysAreNoScopeAtAll(string? key)
    {
        Assert.False(MemoryScopes.IsValid(key));
        Assert.Empty(MemoryScopes.ReadLattice(key));
        Assert.False(MemoryScopes.CanRead(key, "memory"));
    }

    [Fact]
    public async Task SearchFromEveryScopeForEveryScopesItemLeaksNothing()
    {
        await using var os = Os();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        foreach (var (scope, token) in Seeds)
        {
            await Memory(os, scope).RememberFact("animal", $"The {token} lives here.");
        }

        var leaks = 0;
        foreach (var (reader, _) in Seeds)
        {
            foreach (var (owner, token) in Seeds)
            {
                var hits = await Memory(os, reader).Search(token);
                leaks += hits.Count(hit => !MemoryScopes.CanRead(reader, hit.Scope));
                var found = hits.Any(hit => hit.Snippet.Contains(token, StringComparison.Ordinal));
                if (MemoryScopes.CanRead(reader, owner))
                {
                    Assert.True(found, $"{reader} should find {owner}'s {token}.");
                }
                else
                {
                    leaks += found ? 1 : 0;
                }
            }
        }

        Assert.Equal(0, leaks);
    }

    [Fact]
    public async Task ExpandOpensARefInsideTheLatticeAndRefusesOneOutsideIt()
    {
        await using var os = Os();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        await Memory(os, "memory").RememberFact("animal", "The quokka lives here.");
        await Memory(os, "memory/bots/beta").RememberFact("animal", "The axolotl lives here.");

        var baseRef = Assert.Single(await Memory(os, "memory/bots/alpha").Search("quokka")).Ref;
        var opened = await Memory(os, "memory/bots/alpha").Expand(baseRef);
        Assert.Equal("memory", opened.Scope);
        Assert.Contains("quokka", opened.Text, StringComparison.Ordinal);

        var betaRef = Assert.Single(await Memory(os, "memory/bots/beta").Search("axolotl")).Ref;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, "memory/bots/alpha").Expand(betaRef));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, "memory").Expand(betaRef));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Memory(os, "memory/apps/weather").Expand(baseRef));
        await Assert.ThrowsAsync<ArgumentException>(() => Memory(os, "memory").Expand("memory/bots/../x#abc"));
    }

    [Fact]
    public async Task EachScopeKeepsItsOwnKnowledgeGraph()
    {
        await using var os = Os();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        await Memory(os, "memory/bots/alpha").LinkEntities("service:checkout", "reads_from", "db:orders");

        var alphaGraph = await os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", "memory/bots/alpha")).GetGraphViewAsync(null, 10, TestContext.Current.CancellationToken);
        var hostGraph = await os.Get<IKnowledgeStore>(new NeuronId(Brain, "ai.knowledge-store", "memory")).GetGraphViewAsync(null, 10, TestContext.Current.CancellationToken);
        Assert.Contains(alphaGraph.Nodes, static n => n.Id == "service:checkout");
        Assert.DoesNotContain(hostGraph.Nodes, static n => n.Id == "service:checkout");
    }

    [Fact]
    public void AnAgentsMemoryToolsAreKeyedToItsOwnScopeNeverChosenByTheModel()
    {
        var schemas = ToolSchemas.Of(typeof(IMemory));
        Assert.NotEmpty(schemas);
        Assert.All(schemas, schema =>
        {
            Assert.Equal("memory", schema.DefaultKey);
            Assert.Equal("memory/bots/alpha", AgentTools.Scoped(schema, "memory/bots/alpha").DefaultKey);
            Assert.Equal("memory/apps/weather", AgentTools.Scoped(schema, "memory/apps/weather").DefaultKey);
            Assert.Equal("memory", AgentTools.Scoped(schema, "memory/squads/squad-one").DefaultKey);
            Assert.Equal("memory", AgentTools.Scoped(schema, "memory/bots/../x").DefaultKey);
            Assert.Equal("memory", AgentTools.Scoped(schema, null).DefaultKey);
        });

        foreach (var companion in ToolSchemas.Of(typeof(ISessionJournal)).Concat(ToolSchemas.Of(typeof(IWorkingMemory))).Where(static s => s.DefaultKey is not null))
        {
            Assert.Equal("memory/bots/alpha", AgentTools.Scoped(companion, "memory/bots/alpha").DefaultKey);
            Assert.Equal(companion.DefaultKey, AgentTools.Scoped(companion, null).DefaultKey);
        }

        Assert.Equal("memory/bots/alpha", MemoryScopes.CompanionKey("memory/bots/alpha", ISessionJournal.DefaultKey));
        Assert.Equal(ISessionJournal.DefaultKey, MemoryScopes.CompanionKey(null, ISessionJournal.DefaultKey));
        Assert.Equal(ISessionJournal.DefaultKey, MemoryScopes.CompanionKey("memory/squads/squad-one", ISessionJournal.DefaultKey));

        var other = ToolSchemas.Of(typeof(IFocus))[0];
        Assert.Equal(other.DefaultKey, AgentTools.Scoped(other, "memory/bots/alpha").DefaultKey);
    }

    [Fact]
    public void ASharedRoomConfinesAUniversalSpecialistToRoomSafeTools()
    {
        var manifest = new AppManifest(
            Title: "Reviewer",
            Description: "Reviews",
            Operations: [],
            Settings: [],
            Slots: [],
            Agent: new AppAgent("Review.", AllowedContracts: [typeof(IData).FullName!], MemoryScope: MemoryScope.IsolatedBotScope));
        var universal = AgentAppPolicy.Definition(manifest, null, "reviewer", "owner");
        Assert.Contains(typeof(IMemory).FullName!, universal.Contracts);
        Assert.Contains(typeof(IFiles).FullName!, universal.Contracts);

        var confined = SharedRoomAgentPolicy.Confine(universal, "Friends");
        SharedRoomAgentPolicy.AssertConfined(confined);
        Assert.DoesNotContain(typeof(IMemory).FullName!, confined.Contracts);
        Assert.DoesNotContain(typeof(IFiles).FullName!, confined.Contracts);
        Assert.DoesNotContain(typeof(IntoChat.OS.Modules.Apps.Flows.ICodeOrchestration).FullName!, confined.Contracts);
        Assert.All(confined.Contracts, static c => Assert.True(SharedRoomAgentPolicy.IsRoomSafeContract(c), c));
        Assert.Null(confined.MemoryScopeKey);
        Assert.Null(confined.PreferredContracts);
        Assert.Empty(confined.Contexts);
        Assert.False(confined.IncludeComponentOperations);

        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { PreferredContracts = [typeof(IData).FullName!] }));
    }
}
