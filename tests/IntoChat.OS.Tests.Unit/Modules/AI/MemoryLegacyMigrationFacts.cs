using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

// T2: the scopes are data on one brain-scoped MemoryAggregate. The old per-scope keys still reach it; a stored legacy
// per-scope MemoryState is dual-read into the aggregate on first use (never deleted) and each entry is scoped to its key.
public sealed class MemoryLegacyMigrationFacts
{
    private static readonly BrainId Brain = new("legacy-memory");

    private static TestOS Os()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .BuildServiceProvider();
        return TestOS.Local(options =>
        {
            options.DefaultBrain = Brain;
            options.Services = services;
        }).Register(typeof(AIModule).Assembly);
    }

    private static IMemory Memory(TestOS os, string key) => os.Get<IMemory>(new NeuronId(Brain, "ai.memory", key));

    [Fact]
    public async Task LegacyPerScopeStateIsDualReadIntoTheOneAggregateWithoutDataLoss()
    {
        await using var os = Os();
        var legacyKey = MemoryScope.Agent("legacy-bot").ToString();
        var legacyTimestamp = new DateTimeOffset(2025, 12, 1, 10, 0, 0, TimeSpan.Zero);
        // The old per-scope MemoryState shape (camelCase wire JSON) under the old key's record.
        os.SeedStoredState(new NeuronId(Brain, "ai.memory", legacyKey), JsonSerializer.Serialize(new
        {
            revision = 7,
            episodes = new[]
            {
                new { id = "ep-1", agent = "agent-legacy-bot", summary = "The legacy episode survived.", importance = 6, recordedAt = legacyTimestamp },
            },
            facts = new[]
            {
                new { id = "fact-1", subject = "animal", text = "The pangolin lives here.", importance = 8, recordedAt = legacyTimestamp },
            },
            notes = new[]
            {
                new { id = "note-1", kind = "rule", scope = "owner", trust = 1, subject = "legacy-rule", body = "Keep legacy data readable.", importance = 9, recordedAt = legacyTimestamp },
            },
            edges = new[]
            {
                new { sourceEntity = "service:legacy", targetEntity = "db:old", relation = "reads_from", weight = 1.0 },
            },
            synced = false,
            graphImported = false,
        }));

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var memory = Memory(os, legacyKey);

        var snapshot = await memory.Read();
        Assert.Equal(7, snapshot.Revision);
        Assert.Contains(snapshot.Episodes, static e => e.Id == "ep-1" && e.Summary == "The legacy episode survived.");
        Assert.Contains(snapshot.Facts, static f => f.Id == "fact-1" && f.Text == "The pangolin lives here.");
        Assert.Contains(snapshot.Notes, static n => n.Id == "note-1" && n.Body == "Keep legacy data readable.");
        Assert.Contains(snapshot.Edges, static e => e.SourceEntity == "service:legacy" && e.TargetEntity == "db:old");

        // The folded entries belong to the agent overlay, never the brain baseline.
        var baseline = await Memory(os, IMemory.DefaultKey).Read();
        Assert.DoesNotContain(baseline.Facts, static f => f.Id == "fact-1");
        Assert.DoesNotContain(baseline.Notes, static n => n.Id == "note-1");

        // The searchable scope reads its own legacy entries (and the baseline).
        var hits = await memory.Search("pangolin");
        Assert.Contains(hits, static h => h.Snippet.Contains("pangolin", StringComparison.Ordinal));

        // The old record is not deleted; re-reading returns the same entries; an unrelated sibling sees nothing.
        var sibling = await Memory(os, MemoryScope.Agent("other-bot").ToString()).Read();
        Assert.DoesNotContain(sibling.Facts, static f => f.Id == "fact-1");
        Assert.Contains((await memory.Read()).Notes, static n => n.Id == "note-1");
    }

    [Fact]
    public async Task AllFourScopesLiveInOneAggregateWithNoSiblingLeak()
    {
        await using var os = Os();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", Brain));
        var scopeKeys = new[]
        {
            MemoryScope.Brain.ToString(),
            MemoryScope.Agent("alpha").ToString(),
            MemoryScope.Squad("room-1").ToString(),
            MemoryScope.App("weather").ToString(),
        };

        foreach (var key in scopeKeys)
        {
            await Memory(os, key).RememberFact("where", $"token for {key}");
        }

        // All writes went into the one brain-scoped record ("memory"), not into per-scope records.
        foreach (var key in scopeKeys.Where(static key => key != IMemory.DefaultKey))
        {
            Assert.False(os.Journal(Brain).Last(new NeuronId(Brain, "ai.memory", key)) != 0,
                $"Legacy key '{key}' must forward to the baseline aggregate, not write its own state.");
        }

        Assert.Contains((await Memory(os, MemoryScope.Agent("alpha").ToString()).Read()).Facts, static f => f.Text == "token for memory/bots/alpha");
        Assert.Contains(await Memory(os, MemoryScope.Agent("alpha").ToString()).Search("token"), static h => h.Scope == IMemory.DefaultKey);
        Assert.DoesNotContain((await Memory(os, MemoryScope.Agent("alpha").ToString()).Read()).Facts, static f => f.Text.Contains("weather", StringComparison.Ordinal));
        Assert.DoesNotContain((await Memory(os, IMemory.DefaultKey).Read()).Facts, static f => f.Text.Contains("alpha", StringComparison.Ordinal));
        Assert.DoesNotContain((await Memory(os, MemoryScope.App("weather").ToString()).Read()).Facts, static f => f.Text == "token for memory");
        Assert.DoesNotContain(await Memory(os, MemoryScope.App("weather").ToString()).Search("token"), static h => h.Scope == IMemory.DefaultKey);
    }

    [Fact]
    public void ScopeValueObjectValidatesIdentifiersAndIsAClosedUnion()
    {
        Assert.Equal("memory", MemoryScope.Brain.ToString());
        Assert.Equal("memory/bots/alpha", MemoryScope.Agent("Alpha").ToString());
        Assert.Equal("memory/squads/room-1", MemoryScope.Squad("room-1").ToString());
        Assert.Equal("memory/apps/weather", MemoryScope.App("weather").ToString());
        Assert.False(MemoryScope.Brain.ReadsBrainBaseline);
        Assert.True(MemoryScope.Agent("a").ReadsBrainBaseline);
        Assert.True(MemoryScope.Squad("r").ReadsBrainBaseline);
        Assert.False(MemoryScope.App("a").ReadsBrainBaseline);

        Assert.Throws<ArgumentException>(() => MemoryScope.Agent("../escape"));
        Assert.Throws<ArgumentException>(() => MemoryScope.Agent("bad/id"));
        Assert.Throws<ArgumentException>(() => MemoryScope.App(""));
        Assert.Throws<ArgumentException>(() => MemoryScope.Squad(".."));
        Assert.True(MemoryScope.TryParseKey("memory/bots/alpha", out var parsed) && parsed == MemoryScope.Agent("alpha"));
        Assert.False(MemoryScope.TryParseKey("secrets/master-key", out _));
        Assert.False(MemoryScope.TryParseKey("memory/bots/../memory", out _));
    }
}
