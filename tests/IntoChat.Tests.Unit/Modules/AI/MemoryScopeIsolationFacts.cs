using IntoChat.Chat;
using IntoChat.Contracts;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Apps.Agents;
using MemoryScope = IntoChat.Modules.AI.Memory.MemoryScope;

namespace IntoChat.Tests.Unit.Modules.AI;

public sealed class MemoryScopeIsolationFacts
{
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
    public void AnAgentsMemoryToolsAreKeyedToItsOwnScopeNeverChosenByTheModel()
    {
        var schemas = ToolSchemas.Of(typeof(IBrainMemory));
        Assert.NotEmpty(schemas);
        Assert.All(schemas, schema =>
        {
            Assert.Equal(IBrainMemory.DefaultKey, schema.DefaultKey);
            Assert.Equal("memory/bots/alpha", AgentTools.Scoped(schema, "memory/bots/alpha").DefaultKey);
            Assert.Equal("memory/apps/weather", AgentTools.Scoped(schema, "memory/apps/weather").DefaultKey);
            Assert.Equal(IBrainMemory.DefaultKey, AgentTools.Scoped(schema, "memory/squads/squad-one").DefaultKey);
            Assert.Equal(IBrainMemory.DefaultKey, AgentTools.Scoped(schema, "memory/bots/../x").DefaultKey);
            Assert.Equal(IBrainMemory.DefaultKey, AgentTools.Scoped(schema, null).DefaultKey);
        });

        var other = ToolSchemas.Of(typeof(IFocus))[0];
        Assert.Equal(other.DefaultKey, AgentTools.Scoped(other, "memory/bots/alpha").DefaultKey);
    }

    [Fact]
    public void ASharedRoomConfinesTheSeatToPostureInvariantsAndFiltersTheCallerSurfaceToRoomSafeContracts()
    {
        var manifest = new SoftwareScreenSpec(
            Title: "Reviewer",
            Description: "Reviews",
            Operations: [],
            Settings: [],
            Slots: [],
            Agent: new AppAgent("Review.", MemoryScope: IntoChat.Modules.Apps.MemoryScope.IsolatedBotScope));
        var universal = AgentAppPolicy.Definition(manifest, null, "reviewer", "owner");
        Assert.True(universal.IncludeComponentOperations);
        Assert.NotNull(universal.MemoryScopeKey);

        var confined = SharedRoomAgentPolicy.Confine(universal, "Friends");
        SharedRoomAgentPolicy.AssertConfined(confined);
        Assert.Null(confined.MemoryScopeKey);
        Assert.Empty(confined.Contexts);
        Assert.False(confined.IncludeComponentOperations);
        Assert.Null(confined.ToolSources);

        Assert.True(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IDummyRoomSafeContract)));
        Assert.False(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IFiles)));
        Assert.False(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IBrainMemory)));
        Assert.False(SharedRoomAgentPolicy.IsRoomSafeContract(typeof(IData)));

        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { IncludeComponentOperations = true }));
        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { MemoryScopeKey = "memory/bots/reviewer" }));
        Assert.Throws<InvalidOperationException>(() => SharedRoomAgentPolicy.AssertConfined(confined with { ToolSources = ["b1/connection/mcp/x"] }));
    }

    [RoomSafe]
    private interface IDummyRoomSafeContract;
}
