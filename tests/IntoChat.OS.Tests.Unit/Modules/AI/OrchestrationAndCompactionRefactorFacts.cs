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
    public async Task MissionOrchestrator_RejectsOverlappingConcurrentOwnedPaths_AllowsOrderedOwnedPaths_AndRecoversStalledStages()
    {
        var brain = new BrainId("mission-durability-owner");

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Start = new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
        });
        os.Register<WorkNeuron>();
        os.Register<MissionOrchestratorNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var orch = os.Brain.Get<IMissionOrchestrator>(IMissionOrchestrator.DefaultKey);

        // 1. Concurrent sibling stages with overlapping OwnedPaths MUST be rejected.
        var overlappingPlan = new MissionPlanSpec(
            Owner: "mission.planner",
            Key: "overlap-test",
            Title: "Overlapping Concurrent Stages",
            ConversationKey: "conversations/main",
            Stages:
            [
                new MissionStageSpec("s1", "Edit AI", "disciplined-executor", "Edit AI module", [], OwnedPaths: ["src/Modules/AI"]),
                new MissionStageSpec("s2", "Edit AI Agents", "disciplined-executor", "Edit Agents", [], OwnedPaths: ["src/Modules/AI/Agents"]),
            ]);
        await Assert.ThrowsAsync<ArgumentException>(() => orch.PlanMission(overlappingPlan, Ct));

        // 2. Ordered stages (s2 DependsOn s1) MAY touch overlapping OwnedPaths, and stalled stages auto-retry with UpstreamSummaries.
        var validPlan = new MissionPlanSpec(
            Owner: "mission.planner",
            Key: "recovery-test",
            Title: "Ordered & Stalled Recovery",
            ConversationKey: "conversations/main",
            Stages:
            [
                new MissionStageSpec("s1:prep", "Prep Contracts", "disciplined-executor", "Define contract", [], OwnedPaths: ["src/Modules/AI"]),
                new MissionStageSpec("s2:impl", "Implement", "disciplined-executor", "Implement neuron", ["s1:prep"], OwnedPaths: ["src/Modules/AI/Orchestration"], MaxRetries: 1, StageTimeoutSeconds: 30),
            ]);

        var mission = await orch.PlanMission(validPlan, Ct);
        _ = await orch.StartStage(mission.MissionId, "s1:prep", Ct);
        _ = await orch.CompleteStage(mission.MissionId, "s1:prep", new MissionStageOutcome("Contract ready v1"), Ct);

        // Start s2 (Attempt 1), then simulate stall beyond StageTimeoutSeconds (30s).
        // Advancing TestOS clock fires MissionOrchestratorNeuron's 15s stall-watchdog reminder automatically!
        var startedS2 = await orch.StartStage(mission.MissionId, "s2:impl", Ct);
        Assert.Equal(1, Assert.Single(startedS2.Stages, static s => s.StageId == "s2:impl").AttemptCount);

        os.Clock.Advance(TimeSpan.FromSeconds(45));
        _ = await orch.SweepStalledMissions(Ct);

        var afterRetry = await orch.InspectMission(mission.MissionId, Ct);
        Assert.NotNull(afterRetry);
        var s2Retry = Assert.Single(afterRetry!.Stages, static s => s.StageId == "s2:impl");
        Assert.Equal(MissionStageStatus.Ready, s2Retry.Status);
        Assert.Equal(1, s2Retry.AttemptCount);

        // Verify re-emitted MissionStageReady carries Attempt = 2 and UpstreamSummaries from s1!
        var journalPage = await os.Journal(brain).Read(0, 500, Ct);
        var retryReady = journalPage.Signals.Select(static s => s.Signal).OfType<MissionStageReady>()
            .Last(static r => r.StageId == "s2:impl");
        Assert.Equal(2, retryReady.Attempt);
        Assert.Contains(retryReady.UpstreamSummaries ?? [], static u => u.Contains("Contract ready v1", StringComparison.Ordinal));

        // Start s2 again (Attempt 2 > MaxRetries=1) and stall again -> fails terminally.
        _ = await orch.StartStage(mission.MissionId, "s2:impl", Ct);
        os.Clock.Advance(TimeSpan.FromSeconds(45));
        _ = await orch.SweepStalledMissions(Ct);

        var failedSnap = await orch.InspectMission(mission.MissionId, Ct);
        Assert.NotNull(failedSnap);
        Assert.Equal(MissionStatus.Failed, failedSnap!.Status);
    }

    [Fact]
    public async Task InoWorkbench_PersistsCommandWorkReceiptsInState_AndSupportsCancelCommandWork()
    {
        var brain = new BrainId("wb-receipt-owner");
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IntoChat.OS.Host.Execution.IProcessRunner>(new DelayedEchoProcessRunner())
            .AddSingleton<IntoChat.OS.Modules.Apps.DevBox.ILocalDevBoxExecutor>(new NoOpLocalDevBoxExecutor())
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = services;
        });
        os.Register<WorkNeuron>();
        os.Register<IntoChat.OS.Modules.Workspace.DevBox.InoWorkbenchNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var wb = os.Brain.Get<IntoChat.OS.Modules.Apps.DevBox.IInoWorkbench>(IntoChat.OS.Modules.Apps.DevBox.IInoWorkbench.DefaultKey);

        // 1. Completed background command persists receipt in grain state.
        var fastWork = await wb.StartCommandWork("echo", ["fast-ok"], timeoutSeconds: 10, ct: Ct);
        IntoChat.OS.Modules.Apps.DevBox.DevBoxCommandResult? receipt = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            receipt = await wb.ReadCommandWorkResult(fastWork.WorkId, Ct);
            if (receipt is not null) { break; }
            await Task.Delay(25, Ct);
        }

        Assert.NotNull(receipt);
        Assert.Equal(0, receipt!.ExitCode);
        Assert.Contains("fast-ok", receipt.Stdout, StringComparison.Ordinal);

        // 2. Active slow background command can be cancelled cleanly via CancelCommandWork.
        var slowWork = await wb.StartCommandWork("sleep", ["slow-job"], timeoutSeconds: 30, ct: Ct);
        var cancelled = await wb.CancelCommandWork(slowWork.WorkId, Ct);
        Assert.True(cancelled);

        var workSnap = await os.Brain.Get<IWork>(IWork.DefaultKey).Inspect(slowWork.WorkId, Ct);
        Assert.NotNull(workSnap);
        Assert.Equal("cancelled", workSnap!.Phase);
    }

    private sealed class DelayedEchoProcessRunner : IntoChat.OS.Host.Execution.IProcessRunner
    {
        public async Task<IntoChat.OS.Host.Execution.HostProcessResult> RunAsync(
            string file,
            string[] args,
            string workingDirectory,
            IReadOnlyDictionary<string, string>? environment,
            CancellationToken ct)
        {
            if (string.Equals(file, "sleep", StringComparison.OrdinalIgnoreCase))
            {
                await Task.Delay(TimeSpan.FromSeconds(20), ct);
            }

            return new IntoChat.OS.Host.Execution.HostProcessResult(0, string.Join(' ', args), string.Empty);
        }

        public int Detach(string file, string[] args, string workingDirectory) => 0;
    }

    private sealed class NoOpLocalDevBoxExecutor : IntoChat.OS.Modules.Apps.DevBox.ILocalDevBoxExecutor
    {
        public async Task<IntoChat.OS.Modules.Apps.DevBox.DevBoxAgentResponse> ExecuteAsync(
            IntoChat.OS.Modules.Apps.DevBox.DevBoxAgentRequest request,
            CancellationToken ct = default)
        {
            if (string.Equals(request.Executable, "sleep", StringComparison.OrdinalIgnoreCase))
            {
                await Task.Delay(TimeSpan.FromSeconds(20), ct);
            }

            var output = request.Args is { Length: > 0 } ? string.Join(' ', request.Args) : string.Empty;
            return new IntoChat.OS.Modules.Apps.DevBox.DevBoxAgentResponse(
                Ok: true,
                WorkspaceRoot: request.WorkspaceRoot,
                CommandResult: new IntoChat.OS.Modules.Apps.DevBox.DevBoxCommandResult(0, output, string.Empty, 1));
        }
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
