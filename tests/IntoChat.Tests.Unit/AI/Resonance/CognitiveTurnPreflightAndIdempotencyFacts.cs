using DigitalBrain;
using IntoChat.Graph;
using IntoChat.Apps.Skills;
using IntoChat.Treg;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.AI.Resonance.Application;
using IntoChat.Modules.Behaviors;
using IntoChat.Sandbox.Compiler;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.Tests.Unit.AI.Resonance;

public sealed class CognitiveTurnPreflightAndIdempotencyFacts
{
    [Fact]
    public async Task ResonanceContextProvider_memoizes_preflight_across_multi_step_tool_invocations()
    {
        var brain = new BrainId("test-preflight-memo");
        var countingField = new CountingResonanceField();
        var turn = new ResonanceTurnContext(
            Brain: brain,
            ReplyId: "reply-1",
            ConversationKey: "conversations/c-memo",
            RecallQuery: "Read IntoChat.slnx and Directory.Build.props",
            ResonanceField: countingField);

        var provider = new TestableResonanceContextProvider(turn);
        var messages = new List<ChatMessage> { new(ChatRole.User, "Read IntoChat.slnx and Directory.Build.props") };

        var first = await provider.InvokeProvideAsync(messages, TestContext.Current.CancellationToken);
        var second = await provider.InvokeProvideAsync(messages, TestContext.Current.CancellationToken);
        var third = await provider.InvokeProvideAsync(messages, TestContext.Current.CancellationToken);

        Assert.Equal(1, provider.PreflightExecutionCount);
        Assert.Equal(1, countingField.PrepareTurnCalls);
        Assert.Contains("[ResonantPlaybook:v2]", first.Instructions);
        Assert.Equal(first.Instructions, second.Instructions);
        Assert.Equal(first.Instructions, third.Instructions);
    }

    [Fact]
    public async Task IngestReactiveSkillAsync_short_circuits_duplicate_sha256_with_zero_csr_or_graph_rewrites()
    {
        var csrStore = new CountingCsrStore();
        var coordinator = new BrainResonanceCoordinator(csrStore: csrStore);
        var brain = new BrainId("test-skill-digest");
        var snapshot = new SkillSnapshot(
            SkillId: "swe/architect",
            Title: "SWE Architect",
            Summary: "DDD Architecture Gate",
            Version: 1,
            CSharpSource: "using DigitalBrain;",
            FeatureText: "Feature: Architect\n  Scenario: Clean",
            Sha256: "abc123def456",
            IsMounted: true,
            SubscribedSignals: ["orchestration.changed"],
            ScopedContracts: ["ai.orchestrator"],
            ConsentedContracts: ["ai.orchestrator"],
            LastVerification: null,
            PendingRevision: null,
            UpdatedAt: null);

        await coordinator.EnsureHydratedAsync(brain, TestContext.Current.CancellationToken);
        var baselineSaves = csrStore.SaveCount;

        var first = await coordinator.IngestReactiveSkillAsync(brain, snapshot, TestContext.Current.CancellationToken);
        var afterFirstSaves = csrStore.SaveCount;
        var second = await coordinator.IngestReactiveSkillAsync(brain, snapshot, TestContext.Current.CancellationToken);
        var summary = coordinator.GetReadSummary(brain);

        Assert.Equal(first.KnotId, second.KnotId);
        Assert.Equal(first.ContentCasSha256, second.ContentCasSha256);
        Assert.True(afterFirstSaves > baselineSaves);
        Assert.Equal(afterFirstSaves, csrStore.SaveCount);
        Assert.True(summary.NodeCount > 0);
    }

    [Fact]
    public async Task SandboxScriptCompiler_compiles_universal_engineering_skill_scripts_cleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        var skillDir = LocateRepoPath("skills", "intochat", "engineering");
        var bundle = await SkillDirectoryPackager.PackDirectoryAsync(skillDir, ct: ct);
        Assert.Equal("intochat/engineering", bundle.Manifest.SkillId);
        Assert.Equal(4, bundle.Scripts.Length);

        foreach (var script in bundle.Scripts)
        {
            var compilation = await SandboxScriptCompiler.Shared.CompileBehaviorScriptAsync(
                $"intochat/engineering:{script.ScriptId}",
                script.Source,
                ct);
            Assert.True(compilation.Succeeded, $"{script.ScriptId}: {string.Join("; ", compilation.Errors)}");
        }
    }

    private static string LocateRepoPath(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
        {
            dir = dir.Parent;
        }

        var root = dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate IntoChat.slnx root.");
        return Path.Combine([root, .. relativeSegments]);
    }

    private sealed class TestableResonanceContextProvider(ResonanceTurnContext turn)
    {
        private readonly ResonanceContextProvider _inner = new(turn);

        public int PreflightExecutionCount => _inner.PreflightExecutionCount;

        public async ValueTask<AIContext> InvokeProvideAsync(IList<ChatMessage> messages, CancellationToken ct)
        {
            var agent = new ChatClientAgent(new EchoChatClient(), new ChatClientAgentOptions
            {
                AIContextProviders = [_inner],
            });
            _ = await agent.RunAsync(messages, cancellationToken: ct);
            return new AIContext { Instructions = _inner.ResonantPlaybookInstructions };
        }
    }

    private sealed class EchoChatClient : IChatClient
    {
        public void Dispose() { }
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<ChatResponseUpdate>();
    }

    private sealed class CountingResonanceField : IResonanceField
    {
        public int PrepareTurnCalls;

        public Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default)
            => Task.FromResult(new ResonanceFieldGateOutcome());

        public Task<ExpertiseTurnPack> PrepareTurn(string utterance, string conversationKey = "conversations/main", string modality = "chat", string[]? extraCasSeeds = null, CancellationToken ct = default)
        {
            Interlocked.Increment(ref PrepareTurnCalls);
            return Task.FromResult(new ExpertiseTurnPack(false, null, null, [], "[ResonantPlaybook:v2]\n- [zettel:ddd] Clean DDD", ["ino_workbench_read_file"], 1.0));
        }

        public Task RecordEpisode(string runId, string utterance, string replyText, ResonanceEpisodeToolCall[] toolCalls, string modality = "chat", string conversationKey = "conversations/main", CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<GiProjectXRayOutcome> StartProjectXRay(string rootPath, string? projectGoal = null, int maxFiles = 512, bool queueTeacherDistillation = true, CancellationToken ct = default)
            => Task.FromResult(new GiProjectXRayOutcome());

        public Task<GiExportedExpertisePack> ExportExperienceExpertise(string? domainPrefix = null, float minQualityScore = 1.0f, CancellationToken ct = default)
            => Task.FromResult(new GiExportedExpertisePack());

        public Task<int> ImportExperienceExpertise(GiExportedExpertisePack pack, string? experienceAnchor = null, CancellationToken ct = default)
            => Task.FromResult(0);

        public Task<PortableKnowledgeGraph> ExportKnowledgeGraph(string packId, string? domainPrefix = null, float minQualityScore = 0.9f, CancellationToken ct = default)
            => Task.FromResult(new PortableKnowledgeGraph());

        public Task<int> ImportKnowledgeGraph(PortableKnowledgeGraph graph, bool mountScripts = true, CancellationToken ct = default)
            => Task.FromResult(0);

        public Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic = null, int maxFiles = 256, bool useTeacherModel = true, CancellationToken ct = default)
            => Task.FromResult(new GiSourceIngestionOutcome());

        public Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default)
            => Snapshot(ct);

        public Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default)
            => Task.FromResult(new GiReadinessSnapshot());

        public Task<int> SyncMountedSkills(CancellationToken ct = default) => Task.FromResult(0);

        public Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(string skillId, string goalSpecification, CancellationToken ct = default)
            => Task.FromResult(new ResonanceSkillSynthesisOutcome());

        public Task<string> Observe(KnotObservation observation, CancellationToken ct = default)
            => Task.FromResult(observation.PrimaryKnotId);

        public Task<int> Inhibit(KnotInhibition inhibition, CancellationToken ct = default)
            => Task.FromResult(0);
    }

    private sealed class CountingCsrStore : IGraphBCsrStore
    {
        public int SaveCount;

        public ValueTask<bool> TryHydrateArenaAsync(BrainId brain, IntoChat.Graph.IGraphBCsrSerializable arena, CancellationToken ct = default)
            => ValueTask.FromResult(false);

        public ValueTask SaveArenaSnapshotAsync(BrainId brain, IntoChat.Graph.IGraphBCsrSerializable arena, CancellationToken ct = default)
        {
            Interlocked.Increment(ref SaveCount);
            return ValueTask.CompletedTask;
        }
    }
}
