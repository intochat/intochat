using IntoChat.Modules.AI.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Assistant.Tests.Unit;

public sealed class ContextBudgetAndAutoMemoryFacts
{
    [Fact]
    public async Task Preflight_Always_Injects_StandingRules_Preferences_Scratchpad_And_1Hop_Neighbors()
    {
        var memory = new InMemoryBrainMemoryFake(
            standingRules: ["Always verify Native AOT compatibility before shipping."],
            learnedPreferences: ["Prefer concise code-first answers."],
            scratchpad: "Active sprint: Phase M3 context budget.");
        memory.SeedHit("z-1", "fact", "Orleans Grain", "Grains must never use ConfigureAwait(false).");
        memory.SeedNeighbor("z-1", "z-2", "fact", "Orleans Timers", "Use native Orleans timers for grain scheduling.");

        var preflight = new CognitiveTurnPreflight();
        var result = await preflight.PrepareAsync(
            new CognitivePreflightRequest(
                BrainId: "owner",
                Query: "How should Orleans grains handle async?",
                BrainMemory: memory),
            TestContext.Current.CancellationToken);

        Assert.Equal(1, memory.AssembleTurnPackCalls);
        Assert.Contains("Always verify Native AOT compatibility before shipping.", result.StandingRules ?? []);
        Assert.Contains("Prefer concise code-first answers.", result.LearnedPreferences ?? []);
        Assert.Equal("Active sprint: Phase M3 context budget.", result.WorkingScratchpad);
        Assert.Contains("Use native Orleans timers for grain scheduling.", result.NeighborMemorySnippets ?? []);

        var provider = new ResonanceContextProvider(result);
        var instructions = provider.BuildInstructions();
        Assert.NotNull(instructions);
        Assert.Contains("Standing Rules & Preferences:", instructions);
        Assert.Contains("Always verify Native AOT compatibility before shipping.", instructions);
        Assert.Contains("Prefer concise code-first answers.", instructions);
        Assert.Contains("Working Scratchpad:", instructions);
        Assert.Contains("[Related] Use native Orleans timers for grain scheduling.", instructions);
        Assert.NotNull(provider.LastReport);
        Assert.Equal(0, provider.LastReport!.TokenOverflow);
    }

    [Fact]
    public void FortyTurn_LongConversation_Stays_Within_Budget_With_Zero_Overflow_And_Over_50Percent_Savings()
    {
        var turns = new List<ConversationTurn>(40);
        for (var i = 1; i <= 40; i++)
        {
            var role = i % 2 == 1 ? "user" : "assistant";
            var content = $"Turn {i}: Detailed architectural discussion about distributed memory graphs, " +
                          $"token allocation tiers, Zettelkasten neighbor expansion, and Orleans grain state persistence " +
                          $"for bounded context #{i} with strict Native AOT compliance, zero reflection overhead, " +
                          $"deterministic TimeProvider injection, and sliding-window rolling summary compaction.";
            turns.Add(new ConversationTurn(role, content));
        }

        var originalTurnTokens = turns.Sum(static t => ContextBudgetAllocator.EstimateTokens($"{t.Role}: {t.Content}"));
        var allocator = new ContextBudgetAllocator(ContextBudgetAllocator.DefaultBudgetTokens);

        var allocation = allocator.Allocate(new ContextBudgetInput(
            StandingRules: ["Always keep files under 250 LOC."],
            LearnedPreferences: ["Prefer PowerShell 5.1 syntax."],
            WorkingScratchpad: "Compacting 40-turn conversation.",
            ZettelMemories: ["Zettel: Token budgets prevent prompt overflow."],
            ResonantKnowledge: "Playbook: Use sliding-window compaction.",
            ConversationTurns: turns));

        Assert.NotNull(allocation.Instructions);
        Assert.Equal(0, allocation.Report.TokenOverflow);
        Assert.True(allocation.Report.TotalTokensUsed <= ContextBudgetAllocator.DefaultBudgetTokens);
        Assert.True(allocation.Report.CompactedTurnCount > 0);

        var savingsRatio = (double)allocation.Report.TokensSavedByCompaction / originalTurnTokens;
        Assert.True(savingsRatio > 0.50, $"Expected >50% token savings, got {savingsRatio:P1}");
        Assert.Contains("Rolling Summary:", allocation.Instructions);
        Assert.Contains("Recent Turns:", allocation.Instructions);
        Assert.Contains("Turn 40:", allocation.Instructions);
    }

    [Fact]
    public async Task Turn1_Settled_Turn_AutoPersists_To_BrainMemory_And_Is_Recalled_On_Turn2()
    {
        var memory = new InMemoryBrainMemoryFake();
        var pipeline = new AssistantTurnPipeline(
            new CognitiveTurnPreflight(),
            new CapabilityGapAdvisor(),
            Options.Create(new AssistantOptions()));

        var turn1 = await pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest(
                BrainId: "owner",
                Prompt: "Always use TimeProvider instead of DateTime.UtcNow. Remember that our release target is net11.0.",
                EnvironmentAnchor: "conversations/m3-test",
                BrainMemory: memory),
            TestContext.Current.CancellationToken);

        Assert.False(string.IsNullOrWhiteSpace(turn1.ReplyText));
        Assert.Equal(1, memory.SettledTurnCount);
        Assert.Contains(memory.StandingRulesList, static r => r.Contains("TimeProvider", StringComparison.Ordinal));
        Assert.Contains(memory.FactsList, static f => f.Contains("net11.0", StringComparison.Ordinal));

        var preflight2 = await new CognitiveTurnPreflight().PrepareAsync(
            new CognitivePreflightRequest(
                BrainId: "owner",
                Query: "What is our release target and time rule?",
                BrainMemory: memory),
            TestContext.Current.CancellationToken);

        Assert.Contains(preflight2.StandingRules ?? [], static r => r.Contains("TimeProvider", StringComparison.Ordinal));
        Assert.Contains(preflight2.MemorySnippets, static m => m.Contains("net11.0", StringComparison.Ordinal));
    }

    private sealed class InMemoryBrainMemoryFake : IBrainMemory
    {
        private readonly List<string> _rules;
        private readonly List<string> _preferences;
        private readonly List<string> _facts = [];
        private readonly List<BrainMemoryHit> _hits = [];
        private readonly Dictionary<string, List<BrainMemoryHit>> _neighbors = new(StringComparer.Ordinal);
        private string _scratchpad;

        public InMemoryBrainMemoryFake(
            IEnumerable<string>? standingRules = null,
            IEnumerable<string>? learnedPreferences = null,
            string scratchpad = "")
        {
            _rules = standingRules?.ToList() ?? [];
            _preferences = learnedPreferences?.ToList() ?? [];
            _scratchpad = scratchpad;
        }

        public int AssembleTurnPackCalls { get; private set; }
        public int SettledTurnCount { get; private set; }
        public IReadOnlyList<string> StandingRulesList => _rules;
        public IReadOnlyList<string> FactsList => _facts;

        public void SeedHit(string id, string kind, string title, string snippet)
            => _hits.Add(new BrainMemoryHit(id, kind, title, snippet, 0.95));

        public void SeedNeighbor(string parentId, string id, string kind, string title, string snippet)
        {
            if (!_neighbors.TryGetValue(parentId, out var list))
            {
                list = [];
                _neighbors[parentId] = list;
            }
            list.Add(new BrainMemoryHit(id, kind, title, snippet, 0.85));
        }

        public Task<BrainMemoryTurnPack> AssembleTurnPack(string query, string? activeScope = "owner", int limit = 8, CancellationToken ct = default)
        {
            AssembleTurnPackCalls++;
            var recalled = _hits.Select(static h => h.Snippet).Concat(_facts).Take(limit).ToArray();
            return Task.FromResult(new BrainMemoryTurnPack(_rules.ToArray(), _preferences.ToArray(), recalled, string.Join('\n', recalled)));
        }

        public Task<BrainMemoryHit[]> SearchMemory(string query, string? person = null, string? fromIso = null, string? toIso = null, int limit = 8, CancellationToken ct = default)
            => Task.FromResult(_hits.Take(limit).ToArray());

        public Task<BrainMemoryHit[]> ExpandMemoryNeighbors(string memoryId, int limit = 6, CancellationToken ct = default)
            => Task.FromResult(_neighbors.TryGetValue(memoryId, out var list) ? list.Take(limit).ToArray() : []);

        public Task<string> RememberFactOrRule(string subject, string text, string kind = "fact", string scope = "owner", int importance = 7, CancellationToken ct = default)
        {
            var id = $"mem-{Guid.NewGuid():N}";
            if (string.Equals(kind, "rule", StringComparison.OrdinalIgnoreCase)) { _rules.Add(text); }
            else if (string.Equals(kind, "preference", StringComparison.OrdinalIgnoreCase)) { _preferences.Add(text); }
            else { _facts.Add(text); }
            _hits.Add(new BrainMemoryHit(id, kind, subject, text, 0.9));
            return Task.FromResult(id);
        }

        public Task RecordSettledTurn(string conversationId, string runId, string agentId, string? userText, string? replyText, string? memoryScopeKey = null, string? squadScopeKey = null, CancellationToken ct = default)
        {
            SettledTurnCount++;
            return Task.CompletedTask;
        }

        public Task<string> UpsertWorkingNote(string slice = "scratchpad", string? content = null, CancellationToken ct = default)
        {
            if (content is not null) { _scratchpad = content; }
            return Task.FromResult(_scratchpad);
        }

        public Task<BrainMemoryDetail?> ReadMemoryDetail(string memoryIdOrRef, CancellationToken ct = default) => Task.FromResult<BrainMemoryDetail?>(null);
        public Task<string?> ReadMemoryTranscript(string memoryId, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<bool> UpdateMemory(string memoryId, string subject, string text, string? kind = null, int? importance = null, CancellationToken ct = default) => Task.FromResult(false);
        public Task<int> ImportMemoryArchive(string format, string payload, string scope = "owner", CancellationToken ct = default) => Task.FromResult(0);
        public Task<bool> ForgetMemory(string memoryIdOrItemId, CancellationToken ct = default) => Task.FromResult(false);
        public Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default) => Task.FromResult<PersonBriefResult?>(null);
    }
}
