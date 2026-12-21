using DigitalBrain;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;

namespace IntoChat.OS.Tests.Unit.AI.Resonance;

public sealed class ChallengerPreflightMemoizationFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PreflightMemoization_DoesNotLeakStaleResultAcrossDifferentConversationsOrQueries()
    {
        var memo = new PreflightMemoization();
        var perception = new EntityPerceptionService();
        var turn1 = new ResonanceTurnContext(new BrainId("b-1"), "r-1", "conv/1", "inspect binary.exe");
        var turn2 = new ResonanceTurnContext(new BrainId("b-1"), "r-2", "conv/2", "summarize notes");

        var first = await CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn1, perception, "inspect binary.exe", "chat", Ct);
        var second = await CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn2, perception, "summarize notes", "chat", Ct);

        Assert.Equal("inspect binary.exe", first.Query);
        Assert.Equal("summarize notes", second.Query);
        Assert.Equal(2, memo.ExecutionCount);
    }

    [Fact]
    public async Task PreflightMemoization_ConcurrentCallsForSameTurnExecuteOnce()
    {
        var memo = new PreflightMemoization();
        var perception = new EntityPerceptionService();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var field = new GatedResonanceField(gate);
        var turn = new ResonanceTurnContext(new BrainId("b-conc"), "r-conc", "conv/conc", "inspect app.exe", ResonanceField: field);

        var t1 = CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn, perception, "inspect app.exe", "chat", Ct);
        var t2 = CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn, perception, "inspect app.exe", "chat", Ct);
        var t3 = CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn, perception, "inspect app.exe", "chat", Ct);
        _ = gate.TrySetResult();

        var results = await Task.WhenAll(t1, t2, t3);

        Assert.Equal(1, memo.ExecutionCount);
        Assert.Equal(1, field.Calls);
        Assert.Same(results[0], results[1]);
        Assert.Same(results[0], results[2]);
    }

    [Fact]
    public async Task PreflightMemoization_CancellationDoesNotPoisonSubsequentCall()
    {
        var memo = new PreflightMemoization();
        var perception = new EntityPerceptionService();
        var field = new GatedResonanceField(null);
        var turn = new ResonanceTurnContext(new BrainId("b-can"), "r-can", "conv/can", "inspect app.exe", ResonanceField: field);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn, perception, "inspect app.exe", "chat", cts.Token));
        Assert.False(memo.TryGetMemoizedTurn(out _));

        var ok = await CognitiveTurnPreflight.PrepareWithMemoizationAsync(memo, turn, perception, "inspect app.exe", "chat", Ct);
        Assert.Equal("inspect app.exe", ok.Query);
        Assert.Equal(1, memo.ExecutionCount);
    }

    private sealed class GatedResonanceField(TaskCompletionSource? gate) : IResonanceField
    {
        public int Calls;

        public Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default)
            => Task.FromResult(new ResonanceFieldGateOutcome());

        public async Task<ExpertiseTurnPack> PrepareTurn(string utterance, string conversationKey = "conversations/main", string modality = "chat", string[]? extraCasSeeds = null, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            _ = Interlocked.Increment(ref Calls);
            if (gate is not null) { await gate.Task.WaitAsync(ct); }
            return new ExpertiseTurnPack(false, null, null, [], "[ResonantPlaybook:v2]\n- ok", [], 1.0);
        }

        public Task RecordEpisode(string runId, string utterance, string replyText, ResonanceEpisodeToolCall[] toolCalls, string modality = "chat", string conversationKey = "conversations/main", CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<GiProjectXRayOutcome> StartProjectXRay(string rootPath, string? projectGoal = null, int maxFiles = 512, bool queueTeacherDistillation = true, CancellationToken ct = default)
            => Task.FromResult(new GiProjectXRayOutcome());

        public Task<GiExportedExpertisePack> ExportExperienceExpertise(string? domainPrefix = null, float minQualityScore = 1.0f, CancellationToken ct = default)
            => Task.FromResult(new GiExportedExpertisePack());

        public Task<int> ImportExperienceExpertise(GiExportedExpertisePack pack, string? experienceAnchor = null, CancellationToken ct = default) => Task.FromResult(0);
        public Task<PortableKnowledgeGraph> ExportKnowledgeGraph(string packId, string? domainPrefix = null, float minQualityScore = 0.9f, CancellationToken ct = default) => Task.FromResult(new PortableKnowledgeGraph());
        public Task<int> ImportKnowledgeGraph(PortableKnowledgeGraph graph, bool mountScripts = true, CancellationToken ct = default) => Task.FromResult(0);
        public Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic = null, int maxFiles = 256, bool useTeacherModel = true, CancellationToken ct = default) => Task.FromResult(new GiSourceIngestionOutcome());
        public Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default) => Snapshot(ct);
        public Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default) => Task.FromResult(new GiReadinessSnapshot());
        public Task<int> SyncMountedSkills(CancellationToken ct = default) => Task.FromResult(0);
        public Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(string skillId, string goalSpecification, CancellationToken ct = default) => Task.FromResult(new ResonanceSkillSynthesisOutcome());
        public Task<string> Observe(KnotObservation observation, CancellationToken ct = default) => Task.FromResult(observation.PrimaryKnotId);
        public Task<int> Inhibit(KnotInhibition inhibition, CancellationToken ct = default) => Task.FromResult(0);
    }
}
