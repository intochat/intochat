using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class OrchestrationAndCompactionRefactorFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Orchestrator_EnforcesDisjointPathsAcyclicDag_AutoPromotesDependents_AndSyncsNestedIndex()
    {
        var brain = new BrainId("orch-dag-owner");
        await using var os = TestOS.Local(o => o.DefaultBrain = brain);
        os.Register<OrchestratorNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));

        var badId = OrchestrationId.From("swe", "overlap").Value;
        await Assert.ThrowsAsync<ArgumentException>(() => os.Brain.Get<IOrchestrator>(badId).Start("swe", "overlap", "Overlap", "conversations/main",
            [new("a", "A", OwnedPaths: ["src/Modules/AI"]), new("b", "B", OwnedPaths: ["src/Modules/AI/Agents"])], ct: Ct));

        var cycId = OrchestrationId.From("swe", "cycle").Value;
        await Assert.ThrowsAsync<ArgumentException>(() => os.Brain.Get<IOrchestrator>(cycId).Start("swe", "cycle", "Cycle", "conversations/main",
            [new("a", "A", DependsOn: ["b"]), new("b", "B", DependsOn: ["a"])], ct: Ct));

        var parentId = OrchestrationId.From("swe", "parent").Value;
        var parentOrch = os.Brain.Get<IOrchestrator>(parentId);
        var created = await parentOrch.Start("swe", "parent", "Parent Mission", "conversations/main",
            [new("t1", "Prep", "worker", OwnedPaths: ["src/A"]), new("t2", "Verify", "verifier", DependsOn: ["t1"], OwnedPaths: ["src/A/Sub"])], ct: Ct);
        Assert.Equal(TaskPhase.Running, created.Tasks[0].Phase);
        Assert.Equal(TaskPhase.Queued, created.Tasks[1].Phase);

        var afterT1 = await parentOrch.UpdateTask(new("t1", TaskPhase.Completed, DoneSteps: 1, Summary: "Prep done", CauseId: "c-1", WorktreeId: "wt-1"), Ct);
        Assert.Equal("c-1", afterT1.Tasks[0].CauseId);
        Assert.Equal("wt-1", afterT1.Tasks[0].WorktreeId);
        Assert.Equal(TaskPhase.Running, afterT1.Tasks[1].Phase);

        var childId = OrchestrationId.From("swe", "child").Value;
        _ = await os.Brain.Get<IOrchestrator>(childId).Start("swe", "child", "Child Subtask", "conversations/main", parentId: parentId, ct: Ct);
        var active = await os.Brain.Get<IOrchestrator>(IOrchestrator.IndexKey).Active(includeRecentTerminal: false, Ct);
        Assert.Contains(active, o => o.Id == parentId);
        Assert.Contains(active, o => o.Id == childId && o.ParentId == parentId);
    }

    [Fact]
    public async Task Orchestrator_SteerActions_EmitSignals_AndFormatInoTurnRadar()
    {
        var brain = new BrainId("orch-steer-owner");
        await using var os = TestOS.Local(o => o.DefaultBrain = brain);
        os.Register<OrchestratorNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));

        var id = OrchestrationId.From("ino", "steer-1").Value;
        var orch = os.Brain.Get<IOrchestrator>(id);
        _ = await orch.Start("ino", "steer-1", "Deploy Release", "conversations/main", ct: Ct);
        _ = await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Blocked, Question: "Approve prod deploy?"), Ct);

        var activeItems = await os.Brain.Get<IOrchestrator>(IOrchestrator.IndexKey).Active(includeRecentTerminal: false, Ct);
        var radar = AgentTurnHelpers.FormatOrchestrationsRadar(activeItems);
        Assert.NotEmpty(radar);
        Assert.Contains("Deploy Release", radar, StringComparison.Ordinal);
        Assert.Contains("Approve prod deploy?", radar, StringComparison.Ordinal);

        var paused = await orch.Steer(new(SteerAction.Pause), Ct);
        Assert.Equal(TaskPhase.Paused, paused.Phase);
        var resumed = await orch.Steer(new(SteerAction.Resume), Ct);
        Assert.Equal(TaskPhase.Blocked, resumed.Phase);
        var unblockedFirst = await orch.Steer(new(SteerAction.Unblock, Input: "Approved"), Ct);
        Assert.Equal(TaskPhase.Running, unblockedFirst.Phase);
        var prio = await orch.Steer(new(SteerAction.Prioritize, Priority: 5), Ct);
        Assert.Equal(5, prio.Priority);
        _ = await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Blocked, Question: "Confirm?"), Ct);
        var unblocked = await orch.Steer(new(SteerAction.Unblock, Input: "Yes"), Ct);
        Assert.Equal(TaskPhase.Running, unblocked.Phase);
        var cancelled = await orch.Steer(new(SteerAction.Cancel, Input: "Done testing"), Ct);
        Assert.Equal(TaskPhase.Cancelled, cancelled.Phase);

        var journal = await os.Journal(brain).Read(0, 200, Ct);
        Assert.Contains(journal.Signals.Select(static s => s.Signal), static s => s is OrchestrationSteered);
        Assert.Contains(journal.Signals.Select(static s => s.Signal), static s => s is OrchestrationChanged);
    }

    [Fact]
    public async Task InoWorkbench_PersistsCommandWorkReceiptsInState_AndSupportsCancelCommandWork()
    {
        var brain = new BrainId("wb-receipt-owner");
        var services = new ServiceCollection()
            .AddLogging().AddSingleton(TimeProvider.System)
            .AddSingleton<IntoChat.OS.Host.Execution.IProcessRunner>(new DelayedEchoProcessRunner())
            .AddSingleton<ILocalDevBoxExecutor>(new NoOpLocalDevBoxExecutor())
            .BuildServiceProvider();

        await using var os = TestOS.Local(o => { o.DefaultBrain = brain; o.Services = services; });
        os.Register<OrchestratorNeuron>();
        os.Register<InoWorkbenchNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var wb = os.Brain.Get<IInoWorkbench>(IInoWorkbench.DefaultKey);

        var fastWork = await wb.StartCommandWork("echo", ["fast-ok"], timeoutSeconds: 10, ct: Ct);
        DevBoxCommandResult? receipt = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline && receipt is null)
        {
            receipt = await wb.ReadCommandWorkResult(fastWork.Id, Ct);
            if (receipt is null) { await Task.Delay(25, Ct); }
        }
        Assert.NotNull(receipt);
        Assert.Equal(0, receipt!.ExitCode);
        Assert.Contains("fast-ok", receipt.Stdout, StringComparison.Ordinal);

        var slowWork = await wb.StartCommandWork("sleep", ["slow-job"], timeoutSeconds: 30, ct: Ct);
        Assert.True(await wb.CancelCommandWork(slowWork.Id, Ct));
        var snap = await os.Brain.Get<IOrchestrator>(slowWork.Id).Inspect(slowWork.Id, Ct);
        Assert.NotNull(snap);
        Assert.Equal(TaskPhase.Cancelled, snap!.Phase);
    }

    [Fact]
    public async Task ConversationGrainHistoryProvider_CheckpointsExactLastExcludedEntryId_PreservingRecentTurns()
    {
        var entries = Enumerable.Range(1, 10)
            .Select(i => (ConversationEntry)new Said(
                new EntryId($"entry-{i:00}"),
                i % 2 == 1 ? new Participant.Human(new IntoChat.OS.Modules.Identity.Contracts.AccountId("owner")) : new Participant.Assistant("ino"),
                DateTimeOffset.UtcNow, $"Turn message number {i} with detailed context payload."))
            .ToArray();

        var projected = ConversationGrainHistoryProvider.ProjectWindowMessages(ModelContext.FromEntries(entries));
        Assert.Equal(10, projected.Count);
        Assert.Equal(new EntryId("entry-01"), ConversationGrainHistoryProvider.TryGetEntryId(projected[0]));

        EntryId? capturedUpTo = null;
        string? capturedSummary = null;
        var summarizer = new StubSummarizerClient("Summary of older excluded turns.");
        var remaining = (await TurnCompactionFactory.CompactMessagesAsync(
            projected,
            summarizerClient: summarizer,
            summarizeThresholdTokens: 20,
            summarizeMessageThreshold: 4,
            preserveToolResultGroups: 2,
            ct: Ct,
            onCheckpointPersisted: (sum, upTo, _) => { capturedSummary = sum; capturedUpTo = upTo; return Task.CompletedTask; })).ToArray();

        Assert.Equal(1, summarizer.Calls);
        Assert.NotNull(capturedSummary);
        Assert.NotNull(capturedUpTo);
        Assert.NotEqual(new EntryId("entry-10"), capturedUpTo);
        Assert.Contains(remaining, m => m.Text?.Contains("Turn message number 10", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void CapabilityBelt_SelectAndPromote_IsImmutableAndSerializesStructuredToolResultsAsJson()
    {
        var catalog = Enumerable.Range(1, 16).Select(i => AIFunctionFactory.Create(() => "ok", $"domain_tool_{i:00}", $"Domain capability {i}")).ToList();
        var belt = CapabilityBelt.Select(catalog, "domain capability 05", "conv-belt-1", null, ["domain_tool_05"], false, 6);
        Assert.True(belt.ActiveTools.Length <= 6);
        Assert.Contains(belt.ActiveTools.OfType<AIFunction>(), static t => t.Name == "domain_tool_05");
        var deferredName = belt.DeferredCatalog.Keys.First();
        var widened = belt.Promote([deferredName]);
        Assert.DoesNotContain(belt.ActiveTools.OfType<AIFunction>(), t => t.Name == deferredName);
        Assert.Contains(widened.ActiveTools.OfType<AIFunction>(), t => t.Name == deferredName);

        using var doc = JsonDocument.Parse(AntigravityPromptEnvelope.SerializeToolResult(new Dictionary<string, object?> { ["status"] = "ok", ["count"] = 3 }));
        Assert.Equal("ok", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(3, doc.RootElement.GetProperty("count").GetInt32());
    }

    private sealed class DelayedEchoProcessRunner : IntoChat.OS.Host.Execution.IProcessRunner
    {
        public async Task<IntoChat.OS.Host.Execution.HostProcessResult> RunAsync(
            string file, string[] args, string workingDirectory, IReadOnlyDictionary<string, string>? environment, CancellationToken ct)
        {
            if (string.Equals(file, "sleep", StringComparison.OrdinalIgnoreCase)) { await Task.Delay(TimeSpan.FromSeconds(20), ct); }
            return new IntoChat.OS.Host.Execution.HostProcessResult(0, string.Join(' ', args), string.Empty);
        }

        public int Detach(string file, string[] args, string workingDirectory) => 0;
    }

    private sealed class NoOpLocalDevBoxExecutor : ILocalDevBoxExecutor
    {
        public async Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct = default)
        {
            if (string.Equals(request.Executable, "sleep", StringComparison.OrdinalIgnoreCase)) { await Task.Delay(TimeSpan.FromSeconds(20), ct); }
            var output = request.Args is { Length: > 0 } ? string.Join(' ', request.Args) : string.Empty;
            return new DevBoxAgentResponse(true, request.WorkspaceRoot, CommandResult: new DevBoxCommandResult(0, output, string.Empty, 1));
        }
    }

    private sealed class StubSummarizerClient(string summary) : IChatClient
    {
        public int Calls;
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        { Interlocked.Increment(ref Calls); return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, summary))); }
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<ChatResponseUpdate>();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
