using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Orchestration;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class OrchestrationAndCompactionRefactorFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MissionOrchestrator_EnforcesDagOrder_VerificationGates_AndMirrorsToWorkLedger()
    {
        var brain = new BrainId("mission-owner");
        var services = new ServiceCollection()
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = services;
        });
        os.Register<WorkNeuron>();
        os.Register<MissionOrchestratorNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var orch = os.Brain.Get<IMissionOrchestrator>(IMissionOrchestrator.DefaultKey);

        var plan = new MissionPlanSpec(
            Owner: "swe.factory",
            Key: "epic:refactor-1",
            Title: "DDD Orchestration Refactor",
            ConversationKey: "conversations/main",
            Stages:
            [
                new MissionStageSpec("s1:research", "Research", "swe.researcher", "Codegraph + Docs", []),
                new MissionStageSpec("s2:implement", "Implement", "swe.implementer", "Isolated worktree edit", ["s1:research"], WorkspaceIsolation.IsolatedWorktree),
                new MissionStageSpec("s3:verify", "Verify", "swe.verifier", "Aspire OTLP zero-error gate", ["s2:implement"], WorkspaceIsolation.None, VerificationPolicy.AspireOtlpZeroError),
            ]);

        var created = await orch.PlanMission(plan, Ct);
        Assert.Equal(MissionStatus.Running, created.Status);
        Assert.Equal(MissionStageStatus.Ready, created.Stages[0].Status);
        Assert.Equal(MissionStageStatus.Pending, created.Stages[1].Status);
        Assert.Equal(MissionStageStatus.Pending, created.Stages[2].Status);

        // Cannot complete pending s2 before s1 completes.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orch.CompleteStage(created.MissionId, "s2:implement", new MissionStageOutcome("premature"), Ct));

        var afterS1 = await orch.CompleteStage(created.MissionId, "s1:research", new MissionStageOutcome("Research done"), Ct);
        Assert.Equal(MissionStageStatus.Succeeded, afterS1.Stages[0].Status);
        Assert.Equal(MissionStageStatus.Ready, afterS1.Stages[1].Status);

        var afterS2 = await orch.CompleteStage(created.MissionId, "s2:implement", new MissionStageOutcome("Code committed"), Ct);
        Assert.Equal(MissionStageStatus.Ready, afterS2.Stages[2].Status);

        // VerificationPolicy.AspireOtlpZeroError rejects completion without a passing zero-error receipt!
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orch.CompleteStage(created.MissionId, "s3:verify", new MissionStageOutcome("Unverified"), Ct));

        var finalSnap = await orch.CompleteStage(
            created.MissionId,
            "s3:verify",
            new MissionStageOutcome("OTLP clean", new VerificationReceipt(Passed: true, Verifier: "aspire", Summary: "0 errors", ErrorCount: 0)),
            Ct);
        Assert.Equal(MissionStatus.Succeeded, finalSnap.Status);

        // Verify seamless projection mirror into IWork for existing UI screens.
        var workSnap = await os.Brain.Get<IWork>(IWork.DefaultKey).Inspect(created.MissionId, Ct);
        Assert.NotNull(workSnap);
        Assert.Equal("completed", workSnap!.Phase);
        Assert.Equal(3, workSnap.Done);
    }

    [Fact]
    public async Task ConversationGrainHistoryProvider_CheckpointsExactLastExcludedEntryId_PreservingRecentTurns()
    {
        var entries = Enumerable.Range(1, 10)
            .Select(i => (ConversationEntry)new Said(
                new EntryId($"entry-{i:00}"),
                i % 2 == 1 ? new Participant.Human(new IntoChat.OS.Modules.Identity.Contracts.AccountId("owner")) : new Participant.Assistant("ino"),
                DateTimeOffset.UtcNow,
                $"Turn message number {i} with detailed context payload."))
            .ToArray();

        var window = ModelContext.FromEntries(entries);
        var projected = ConversationGrainHistoryProvider.ProjectWindowMessages(window);
        Assert.Equal(10, projected.Count);
        Assert.Equal(new EntryId("entry-01"), ConversationGrainHistoryProvider.TryGetEntryId(projected[0]));
        Assert.Equal(new EntryId("entry-10"), ConversationGrainHistoryProvider.TryGetEntryId(projected[^1]));

        EntryId? capturedUpTo = null;
        string? capturedSummary = null;
        var summarizer = new StubSummarizerClient("Summary of older excluded turns.");
        var compacted = await TurnCompactionFactory.CompactMessagesAsync(
            projected,
            summarizerClient: summarizer,
            summarizeThresholdTokens: 20,
            summarizeMessageThreshold: 4,
            preserveToolResultGroups: 2,
            ct: Ct,
            onCheckpointPersisted: (sum, upTo, _) =>
            {
                capturedSummary = sum;
                capturedUpTo = upTo;
                return Task.CompletedTask;
            });

        var remaining = compacted.ToArray();

        // Summarizer ran once (merged trigger!), persisted an excluded EntryId strictly earlier than preserved recent turns!
        Assert.Equal(1, summarizer.Calls);
        Assert.NotNull(capturedSummary);
        Assert.NotNull(capturedUpTo);
        Assert.NotEqual(new EntryId("entry-10"), capturedUpTo);
        Assert.NotEqual(new EntryId("entry-09"), capturedUpTo);
        Assert.Contains(remaining, m => m.Text?.Contains("Turn message number 10", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void CapabilityBelt_SelectAndPromote_IsImmutableAndSerializesStructuredToolResultsAsJson()
    {
        var catalog = Enumerable.Range(1, 16)
            .Select(i => AIFunctionFactory.Create(() => "ok", $"domain_tool_{i:00}", $"Domain capability {i}"))
            .ToList();

        var belt = CapabilityBelt.Select(
            catalog,
            userIntent: "domain capability 05",
            conversationKey: "conv-belt-1",
            fastPath: null,
            preferredToolNames: ["domain_tool_05"],
            requireApprovalForWrites: false,
            maxSlots: 6);

        Assert.True(belt.ActiveTools.Length <= 6);
        Assert.Contains(belt.ActiveTools.OfType<AIFunction>(), static t => t.Name == "domain_tool_05");
        Assert.NotEmpty(belt.DeferredCatalog);

        var deferredName = belt.DeferredCatalog.Keys.First();
        var widened = belt.Promote([deferredName]);
        Assert.DoesNotContain(belt.ActiveTools.OfType<AIFunction>(), t => t.Name == deferredName);
        Assert.Contains(widened.ActiveTools.OfType<AIFunction>(), t => t.Name == deferredName);

        // AntigravityPromptEnvelope must serialize structured objects to JSON rather than C# type names.
        var dictResult = new Dictionary<string, object?> { ["status"] = "ok", ["count"] = 3 };
        var serialized = AntigravityPromptEnvelope.SerializeToolResult(dictResult);
        using var doc = JsonDocument.Parse(serialized);
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(3, doc.RootElement.GetProperty("count").GetInt32());
    }

    private sealed class StubSummarizerClient(string summary) : IChatClient
    {
        public int Calls;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, summary)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<ChatResponseUpdate>();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
