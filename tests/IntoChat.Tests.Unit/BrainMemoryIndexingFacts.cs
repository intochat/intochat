using System.Diagnostics;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Storage;
using IntoChat.Software.Memory;
using IntoChat.Software.Memory.Contracts;
using IntoChat.Software.Memory.Internal;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using MemoryScope = IntoChat.Sdk.Memory.MemoryScope;

namespace IntoChat.Tests.Unit;

public sealed class BrainMemoryIndexingFacts
{
    [Fact]
    public async Task GetContextAsync_ReflectsSupersessionForgetRestorationImportanceOrderAndReactivation()
    {
        var ct = TestContext.Current.CancellationToken;
        var state = new InMemoryNeuronState<MemoryLedgerState>();
        var graph = new InMemoryZettelGraph();
        var vectors = new PgVectorHybridStore();
        var memory = CreateBrainMemory(state, graph, vectors);

        var ruleUri = new StorageRef(new StorageUri("storage://notes/rules/deploy.md"), MediaType: "text/markdown");
        var prefUri = new StorageRef(new StorageUri("settings://editor-theme"), MediaType: "text/plain");

        var ruleLow = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "rule", "Low Rule", "Always run unit tests", VerbatimQuote: "Always run unit tests", Importance: 3),
            ct);
        var ruleV1 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "rule", "Deploy Rule v1", "Deploy on Mondays only", [ruleUri], "Deploy on Mondays only", Importance: 9),
            ct);
        var spaceRule = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Space("team-alpha"), "rule", "Space Rule", "Use shared sprint board", VerbatimQuote: "Use shared sprint board", Importance: 8),
            ct);
        var prefV1 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "preference", "Theme v1", "Prefer light theme", [prefUri], "Prefer light theme", Importance: 6),
            ct);
        var prefHigh = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "preference", "Verbosity", "Keep answers concise", VerbatimQuote: "Keep answers concise", Importance: 10),
            ct);

        // Initial check: active rules & preferences ordered by Importance desc, respecting scope isolation
        var initialOwner = await memory.GetContextAsync("deploy", MemoryScope.Brain, limit: 4, ct);
        Assert.Equal(["Deploy on Mondays only", "Always run unit tests"], initialOwner.Rules);
        Assert.Equal(["Keep answers concise", "Prefer light theme"], initialOwner.Preferences);

        var initialSpace = await memory.GetContextAsync("sprint", MemoryScope.Space("team-alpha"), limit: 4, ct);
        Assert.Equal(["Use shared sprint board"], initialSpace.Rules);
        Assert.Empty(initialSpace.Preferences);

        // Supersede ruleV1 -> ruleV2 and prefV1 -> prefV2
        var ruleV2 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "rule", "Deploy Rule v2", "Deploy on Tuesdays only", [ruleUri], "Deploy on Tuesdays only", Importance: 5),
            ct);
        var prefV2 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "preference", "Theme v2", "Prefer dark theme", [prefUri], "Prefer dark theme", Importance: 12),
            ct);

        var afterSupersede = await memory.GetContextAsync("deploy", MemoryScope.Brain, limit: 4, ct);
        Assert.Equal(["Deploy on Tuesdays only", "Always run unit tests"], afterSupersede.Rules);
        Assert.Equal(["Prefer dark theme", "Keep answers concise"], afterSupersede.Preferences);

        // Multi-level supersession: ruleV2 -> ruleV3
        var ruleV3 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "rule", "Deploy Rule v3", "Deploy any weekday", [ruleUri], "Deploy any weekday", Importance: 11),
            ct);

        var afterThird = await memory.GetContextAsync("deploy", MemoryScope.Brain, limit: 4, ct);
        Assert.Equal(["Deploy any weekday", "Always run unit tests"], afterThird.Rules);

        // Forget ruleV3 -> restores ruleV2 (while ruleV1 remains superseded by ruleV2)
        Assert.True(await memory.ForgetAsync(ruleV3, ct));
        var afterForgetV3 = await memory.GetContextAsync("deploy", MemoryScope.Brain, limit: 4, ct);
        Assert.Equal(["Deploy on Tuesdays only", "Always run unit tests"], afterForgetV3.Rules);

        // Forget ruleV2 -> restores ruleV1
        Assert.True(await memory.ForgetAsync(ruleV2, ct));
        var afterForgetV2 = await memory.GetContextAsync("deploy", MemoryScope.Brain, limit: 4, ct);
        Assert.Equal(["Deploy on Mondays only", "Always run unit tests"], afterForgetV2.Rules);

        // Forget prefV2 -> restores prefV1; forget spaceRule -> removes it permanently
        Assert.True(await memory.ForgetAsync(prefV2, ct));
        Assert.True(await memory.ForgetAsync(spaceRule, ct));
        Assert.False(await memory.ForgetAsync("mem-does-not-exist", ct));
        Assert.Empty((await memory.GetContextAsync("sprint", MemoryScope.Space("team-alpha"), limit: 4, ct)).Rules);

        var beforeReactivation = await memory.GetContextAsync("deploy", MemoryScope.Brain, limit: 4, ct);
        Assert.Equal(["Deploy on Mondays only", "Always run unit tests"], beforeReactivation.Rules);
        Assert.Equal(["Keep answers concise", "Prefer light theme"], beforeReactivation.Preferences);

        // Simulate grain deactivation & reactivation over the same persisted state
        var reactivated = CreateBrainMemory(state, graph, vectors);
        await reactivated.OnActivateAsync(ct);

        var afterReactivation = await reactivated.GetContextAsync("deploy", MemoryScope.Brain, limit: 4, ct);
        Assert.Equal(beforeReactivation.Rules, afterReactivation.Rules);
        Assert.Equal(beforeReactivation.Preferences, afterReactivation.Preferences);
        Assert.Equal(beforeReactivation.PromptBlock, afterReactivation.PromptBlock);
        Assert.Equal(
            beforeReactivation.Memories.Select(static h => h.MemoryId).ToArray(),
            afterReactivation.Memories.Select(static h => h.MemoryId).ToArray());

        // Suppress unused variable warnings
        Assert.NotNull(ruleLow);
        Assert.NotNull(ruleV1);
        Assert.NotNull(prefV1);
        Assert.NotNull(prefHigh);
    }

    [Fact]
    public async Task SearchAsync_GatesLexicalFallbackAndPreservesExactSubstringRecall()
    {
        var ct = TestContext.Current.CancellationToken;
        var state = new InMemoryNeuronState<MemoryLedgerState>();
        var graph = new InMemoryZettelGraph();
        var fakeVectors = new ControllableVectorIndex();
        var memory = CreateBrainMemory(state, graph, fakeVectors);

        var id1 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "episode", "Prefers Ctrl + / hotkey", "Keyboard shortcut for command palette", VerbatimQuote: "Ctrl + /"),
            ct);
        var id2 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "episode", "AuthenticationService timeout", "Investigated OAuth token refresh latency", VerbatimQuote: "OAuth token refresh"),
            ct);
        var id3 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Space("private-room"), "episode", "Room Ctrl + / note", "Space-only shortcut note", VerbatimQuote: "Space-only"),
            ct);
        var id4 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "fact", "Vector candidate A", "Unrelated text A", VerbatimQuote: "A"),
            ct);
        var id5 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "fact", "Vector candidate B", "Unrelated text B", VerbatimQuote: "B"),
            ct);

        // 1. When vector search yields >= limit authorized hits with Score > 0.5, lexical fallback is skipped
        //    and top-limit vector hits are returned.
        fakeVectors.NextHits =
        [
            new VectorPointerHit(id4, "owner", 0.92),
            new VectorPointerHit(id5, "owner", 0.81),
        ];
        var vectorSatisfied = await memory.SearchAsync(new MemoryQuery("hotkey", MemoryScope.Brain, Limit: 2), ct);
        Assert.Equal([id4, id5], vectorSatisfied.Select(static h => h.MemoryId).ToArray());

        // 2. When vector search returns fewer than limit hits above 0.5 (including a low-scoring 0.3 hit),
        //    lexical fallback fills remaining slots with exact token match.
        fakeVectors.NextHits =
        [
            new VectorPointerHit(id4, "owner", 0.90),
            new VectorPointerHit(id5, "owner", 0.30),
        ];
        var hybrid = await memory.SearchAsync(new MemoryQuery("hotkey", MemoryScope.Brain, Limit: 2), ct);
        Assert.Equal([id4, id1], hybrid.Select(static h => h.MemoryId).ToArray());
        Assert.Equal(0.5, hybrid[1].Score);

        // 2b. When vector search returns hits at exactly 0.5 (not strictly > 0.5), lexical fallback still runs
        fakeVectors.NextHits =
        [
            new VectorPointerHit(id4, "owner", 0.5),
        ];
        var boundaryHits = await memory.SearchAsync(new MemoryQuery("hotkey", MemoryScope.Brain, Limit: 2), ct);
        Assert.Equal([id4, id1], boundaryHits.Select(static h => h.MemoryId).ToArray());

        // 3. Partial-word substring ("Auth" matching "AuthenticationService") and multi-token phrase with interior token
        fakeVectors.NextHits = [];
        var partialWord = await memory.SearchAsync(new MemoryQuery("Auth", MemoryScope.Brain, Limit: 4), ct);
        Assert.Contains(partialWord, h => h.MemoryId == id2);

        var interiorTokenPhrase = await memory.SearchAsync(new MemoryQuery("OAuth token refresh", MemoryScope.Brain, Limit: 4), ct);
        Assert.Contains(interiorTokenPhrase, h => h.MemoryId == id2);

        // 4. Pure punctuation / non-token substring ("+ /") still recalls accurately and respects scope isolation
        var punctuationOwner = await memory.SearchAsync(new MemoryQuery("+ /", MemoryScope.Brain, Limit: 4), ct);
        Assert.Contains(punctuationOwner, h => h.MemoryId == id1);
        Assert.DoesNotContain(punctuationOwner, h => h.MemoryId == id3);

        var punctuationSpace = await memory.SearchAsync(new MemoryQuery("+ /", MemoryScope.Space("private-room"), Limit: 4), ct);
        Assert.Single(punctuationSpace);
        Assert.Equal(id3, punctuationSpace[0].MemoryId);

        // 5. Kind filter is respected in lexical fallback
        var kindFiltered = await memory.SearchAsync(new MemoryQuery("hotkey", MemoryScope.Brain, Limit: 4, Kind: "fact"), ct);
        Assert.Empty(kindFiltered);

        // 6. Forgetting removes the entry from token index so lexical fallback no longer returns it
        Assert.True(await memory.ForgetAsync(id1, ct));
        var afterForget = await memory.SearchAsync(new MemoryQuery("hotkey", MemoryScope.Brain, Limit: 4), ct);
        Assert.DoesNotContain(afterForget, h => h.MemoryId == id1);
    }

    [Fact]
    public async Task OrleansReactivation_ProducesIdenticalTurnPackAfterSupersessionAndForget()
    {
        var ct = TestContext.Current.CancellationToken;
        var vectors = new PgVectorHybridStore();
        var graph = new InMemoryZettelGraph();

        await using var harness = await SoftwareTestHarness<MemorySoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "index-reactivation-user",
            configureFakes: services =>
            {
                services.RemoveAll<IVectorIndex>();
                services.RemoveAll<IMemoryGraph>();
                services.AddSingleton<IVectorIndex>(vectors);
                services.AddSingleton<IMemoryGraph>(graph);
            },
            ct: ct);

        var memory = harness.Get<IMemory>();
        var prefUri = new StorageRef(new StorageUri("settings://summary-style"), MediaType: "text/plain");
        await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "rule", "Testing Rule", "Always verify edge cases", VerbatimQuote: "Always verify edge cases", Importance: 9),
            ct);
        await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "preference", "Style v1", "Use bullet lists", [prefUri], "Use bullet lists", Importance: 7),
            ct);
        var styleV2 = await memory.RememberAsync(
            new MemoryDraft(MemoryScope.Brain, "preference", "Style v2", "Use numbered lists", [prefUri], "Use numbered lists", Importance: 8),
            ct);
        await memory.ForgetAsync(styleV2, ct);

        var before = await memory.AssembleTurnPackAsync("edge cases", MemoryScope.Brain, limit: 4, ct);
        await harness.DeactivateGrainAsync<IMemory>(ct: ct);
        var after = await memory.AssembleTurnPackAsync("edge cases", MemoryScope.Brain, limit: 4, ct);

        Assert.Equal(before.StandingRules, after.StandingRules);
        Assert.Equal(before.LearnedPreferences, after.LearnedPreferences);
        Assert.Equal(before.FormattedInstructionsBlock, after.FormattedInstructionsBlock);
        Assert.Equal(
            before.RecalledHits.Select(static h => h.MemoryId).ToArray(),
            after.RecalledHits.Select(static h => h.MemoryId).ToArray());
    }

    [Fact]
    public async Task GetContextAsync_BenchmarkOn5000HistoricalEpisodesAnd20ActiveRulesAndPreferences()
    {
        var ct = TestContext.Current.CancellationToken;
        const int historicalEpisodes = 5_000;
        const int activeRules = 10;
        const int activePreferences = 10;
        const int iterations = 200;
        const int limit = 8;

        var smallState = new InMemoryNeuronState<MemoryLedgerState>();
        var largeState = new InMemoryNeuronState<MemoryLedgerState>();
        var baseTime = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        var topVectorHits = new List<VectorPointerHit>(limit);
        for (var i = 0; i < activeRules; i++)
        {
            var id = $"mem-rule-{i:D4}";
            var rec = new MemoryRecord(id, MemoryScope.Brain, "rule", $"Rule {i}", $"Standing rule summary {i}", [], $"Standing rule summary {i}", 10 - (i % 5), baseTime);
            smallState.State.Entries[id] = rec;
            largeState.State.Entries[id] = rec;
            if (topVectorHits.Count < limit)
            {
                topVectorHits.Add(new VectorPointerHit(id, "owner", 0.95 - (i * 0.01)));
            }
        }

        for (var i = 0; i < activePreferences; i++)
        {
            var id = $"mem-pref-{i:D4}";
            var rec = new MemoryRecord(id, MemoryScope.Brain, "preference", $"Preference {i}", $"Preference summary {i}", [], $"Preference summary {i}", 8 - (i % 4), baseTime);
            smallState.State.Entries[id] = rec;
            largeState.State.Entries[id] = rec;
        }

        for (var i = 0; i < historicalEpisodes; i++)
        {
            var id = $"mem-ep-{i:D5}";
            largeState.State.Entries[id] = new MemoryRecord(
                id,
                MemoryScope.Brain,
                "episode",
                $"Episode {i}",
                $"Historical episode summary number {i} discussing project milestones and architecture",
                [],
                $"Historical episode summary number {i}",
                1,
                baseTime);
        }

        var smallVectors = new ControllableVectorIndex { NextHits = topVectorHits.ToArray() };
        var largeVectors = new ControllableVectorIndex { NextHits = topVectorHits.ToArray() };

        var smallMemory = CreateBrainMemory(smallState, new InMemoryZettelGraph(), smallVectors);
        var largeMemory = CreateBrainMemory(largeState, new InMemoryZettelGraph(), largeVectors);
        await smallMemory.OnActivateAsync(ct);
        await largeMemory.OnActivateAsync(ct);

        // Warmup
        for (var i = 0; i < 10; i++)
        {
            await smallMemory.GetContextAsync("project milestones", MemoryScope.Brain, limit, ct);
            await largeMemory.GetContextAsync("project milestones", MemoryScope.Brain, limit, ct);
        }

        var (smallMs, smallBytes) = await MeasureAsync(smallMemory, iterations, limit, ct);
        var (largeMs, largeBytes) = await MeasureAsync(largeMemory, iterations, limit, ct);

        Console.WriteLine($"[Benchmark] 20 entries: {smallMs:F2} ms ({smallMs / iterations * 1000:F1} us/op), {smallBytes / iterations:N0} B/op");
        Console.WriteLine($"[Benchmark] 5,020 entries: {largeMs:F2} ms ({largeMs / iterations * 1000:F1} us/op), {largeBytes / iterations:N0} B/op");

        // Allocations must not scale linearly with the 5,000 historical episodes
        var smallBytesPerOp = smallBytes / iterations;
        var largeBytesPerOp = largeBytes / iterations;
        Assert.True(
            largeBytesPerOp <= Math.Max(smallBytesPerOp * 2, smallBytesPerOp + 4096),
            $"Expected 5,020-entry GetContextAsync allocations ({largeBytesPerOp:N0} B/op) to stay independent of 5,000 historical episodes (20-entry baseline: {smallBytesPerOp:N0} B/op).");

        // Verify correctness on the 5,020-entry ledger
        var ctx = await largeMemory.GetContextAsync("project milestones", MemoryScope.Brain, limit, ct);
        Assert.Equal(activeRules, ctx.Rules.Length);
        Assert.Equal(activePreferences, ctx.Preferences.Length);
        Assert.Equal(limit, ctx.Memories.Length);
    }

    private static async Task<(double ElapsedMs, long AllocatedBytes)> MeasureAsync(
        BrainMemory memory,
        int iterations,
        int limit,
        CancellationToken ct)
    {
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < iterations; i++)
        {
            _ = await memory.GetContextAsync("project milestones", MemoryScope.Brain, limit, ct);
        }

        var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        return (elapsed, Math.Max(0, allocAfter - allocBefore));
    }

    private static BrainMemory CreateBrainMemory(
        InMemoryNeuronState<MemoryLedgerState> state,
        IMemoryGraph graph,
        IVectorIndex vectors)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(clock)
            .BuildServiceProvider();

        var memory = new BrainMemory(
            state,
            graph,
            vectors,
            Options.Create(new MemoryOptions { RequireVerbatimGrounding = true }));
        memory.AttachTestContext(NeuronId.For<IMemory>(new BrainId("alice")), services);
        return memory;
    }

    private sealed class ControllableVectorIndex : IVectorIndex
    {
        public VectorPointerHit[] NextHits { get; set; } = [];

        public Task UpsertPointerAsync(string memoryId, float[] vector, string scopeKey, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<VectorPointerHit[]> SearchAsync(float[] queryVector, string[] allowedScopes, int limit = 8, CancellationToken ct = default)
            => Task.FromResult(NextHits);

        public Task DeleteAsync(string memoryId, CancellationToken ct = default)
            => Task.CompletedTask;

        Task INeuron.Fire(Impulse<Signal> impulse) => Task.CompletedTask;
        IAsyncEnumerable<Impulse<Signal>> INeuron.Propagate(Impulse<Signal> impulse, CancellationToken ct) => AsyncEnumerable.Empty<Impulse<Signal>>();
        Task INeuron.Connect(SynapseEdge edge, CancellationToken ct) => Task.CompletedTask;
        Task INeuron.Disconnect(SynapseId synapseId, CancellationToken ct) => Task.CompletedTask;
        ValueTask<SynapseEdge[]> INeuron.Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());
        Task INeuron.Reinforce(CauseId cause, Outcome outcome, CancellationToken ct) => Task.CompletedTask;
    }
}
