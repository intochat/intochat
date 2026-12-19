using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;
using MemoryScope = IntoChat.OS.Modules.AI.Memory.MemoryScope;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

// The four-scope visibility lattice (one brain-scoped MemoryAggregate): each scope reads itself, overlays and squads also
// read the baseline, and nothing else leaks. Old per-scope keys still reach the same aggregate through the key adapter.
public sealed class MemoryScopeIsolationFacts
{
    private static readonly BrainId Brain = new("owner");

    private static readonly (string Scope, string Token)[] Seeds =
    [
        (MemoryScope.Brain.ToString(), "quokka"),
        (MemoryScope.Agent("alpha").ToString(), "narwhal"),
        (MemoryScope.Agent("beta").ToString(), "axolotl"),
        (MemoryScope.Squad("squad-one").ToString(), "pangolin"),
        (MemoryScope.App("weather").ToString(), "capybara"),
    ];

    private static TestOS Os()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .BuildServiceProvider();
        return TestOS.Local(options => options.Services = services).Register(typeof(AIModule).Assembly);
    }

    private static IMemory Memory(TestOS os, string scope) => os.Get<IMemory>(new NeuronId(Brain, "ai.memory", scope));

    private static MemoryScope Scope(string key) => MemoryScope.TryParseKey(key, out var scope) ? scope : MemoryScope.Brain;

    [Fact]
    public void TheLatticeReadsItselfAndOnlyTheBaselineAbove()
    {
        Assert.Equal(["memory"], MemoryScope.Brain.ReadLattice().Select(static s => s.ToString()));
        Assert.Equal(["memory/bots/alpha", "memory"], MemoryScope.Agent("alpha").ReadLattice().Select(static s => s.ToString()));
        Assert.Equal(["memory/squads/squad-one", "memory"], MemoryScope.Squad("squad-one").ReadLattice().Select(static s => s.ToString()));
        Assert.Equal(["memory/apps/weather"], MemoryScope.App("weather").ReadLattice().Select(static s => s.ToString()));

        Assert.False(Scope("memory").MayRead(Scope("memory/bots/alpha")));
        Assert.False(Scope("memory/bots/alpha").MayRead(Scope("memory/bots/beta")));
        Assert.False(Scope("memory/bots/alpha").MayRead(Scope("memory/squads/squad-one")));
        Assert.False(Scope("memory/apps/weather").MayRead(Scope("memory")));
        Assert.True(Scope("memory/bots/alpha").MayRead(Scope("memory")));

        Assert.True(Scope("memory/bots/alpha").IsAgentAssignable);
        Assert.True(Scope("memory/apps/weather").IsAgentAssignable);
        Assert.False(Scope("memory").IsAgentAssignable);
        Assert.False(Scope("memory/squads/squad-one").IsAgentAssignable);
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
        Assert.False(MemoryScope.TryParseKey(key, out _));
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
            var readerScope = Scope(reader);
            foreach (var (owner, token) in Seeds)
            {
                var hits = await Memory(os, reader).Search(token);
                leaks += hits.Count(hit => !readerScope.MayRead(Scope(hit.Scope)));
                var found = hits.Any(hit => hit.Snippet.Contains(token, StringComparison.Ordinal));
                if (readerScope.MayRead(Scope(owner)))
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
    public async Task EachScopeKeepsItsOwnEntityGraph()
    {
        await using var os = Os();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        await Memory(os, "memory/bots/alpha").LinkEntities("service:checkout", "reads_from", "db:orders");

        var alphaSnapshot = await Memory(os, "memory/bots/alpha").Read();
        var hostSnapshot = await Memory(os, "memory").Read();
        Assert.Contains(alphaSnapshot.Edges, static e => e.SourceEntity == "service:checkout" && e.TargetEntity == "db:orders");
        Assert.DoesNotContain(hostSnapshot.Edges, static e => e.SourceEntity == "service:checkout");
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

        var other = ToolSchemas.Of(typeof(IFocus))[0];
        Assert.Equal(other.DefaultKey, AgentTools.Scoped(other, "memory/bots/alpha").DefaultKey);
    }

    [Fact]
    public void ASharedRoomConfinesTheSeatToPostureInvariantsAndFiltersTheCallerSurfaceToRoomSafeContracts()
    {
        var manifest = new AppManifest(
            Title: "Reviewer",
            Description: "Reviews",
            Operations: [],
            Settings: [],
            Slots: [],
            Agent: new AppAgent("Review.", MemoryScope: IntoChat.OS.Modules.Apps.MemoryScope.IsolatedBotScope));
        var universal = AgentAppPolicy.Definition(manifest, null, "reviewer", "owner");
        Assert.True(universal.IncludeComponentOperations);
        Assert.NotNull(universal.MemoryScopeKey);

        var confined = SharedRoomAgentPolicy.Confine(universal, "Friends");
        SharedRoomAgentPolicy.AssertConfined(confined);
        Assert.Null(confined.MemoryScopeKey);
        Assert.Empty(confined.Contexts);
        Assert.False(confined.IncludeComponentOperations);
        Assert.Null(confined.ToolSources);

        // The room filter keeps only [RoomSafe] contracts on the caller-derived surface.
        Assert.True(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IConversation)));
        Assert.False(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IFiles)));
        Assert.False(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IMemory)));
        Assert.False(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IData)));

        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { IncludeComponentOperations = true }));
        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { MemoryScopeKey = "memory/bots/reviewer" }));
        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { ToolSources = ["b1/connection/mcp/x"] }));
    }
}
