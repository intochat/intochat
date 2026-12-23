using System.Runtime.CompilerServices;
using IntoChat.Capabilities.Secrets;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Inference;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using IntoChat.Neurons;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Modules.AI;

public sealed class AgentRunLifecycleFacts
{
    private static readonly BrainId OwnerBrain = new("owner-lifecycle");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CancelledRunCannotBeOverwrittenByLateFailReplyOrCompleteReplyAndDoesNotKillNextRun()
    {
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(NoSecretsRedactor.Instance)
            .BuildServiceProvider();
        var start = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        await using var os = TestHost.Local(o =>
        {
            o.Start = start;
            o.Services = services;
        })
            .Register<ConversationNeuron>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var convId = new NeuronId(OwnerBrain, ChatDefaults.ThreadNeuronType, "conversations/race-guard");
        await UnitChatTestHelpers.ConfigureThreadAsync(os, convId, ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, "Ino", "ino", Ct);

        // 1. Start Run 1 and stream a partial chunk.
        var run1 = await UnitChatTestHelpers.BeginReplyAsync(os, convId, "ino", EntryIds.Said("run-1").Value, Ct);
        await UnitChatTestHelpers.StreamDeltaAsync(os, convId, run1.ReplyId, "Partial answer", Ct);

        // 2. User stops Run 1 -> status becomes Cancelled.
        await UnitChatTestHelpers.StopThreadAsync(os, convId, Ct);
        var afterStop = await UnitChatTestHelpers.ReadThreadAsync(os, convId, ct: Ct);
        Assert.Null(afterStop.Active);
        var closedRun1 = Assert.Single(afterStop.Runs);
        Assert.Equal(run1.ReplyId, closedRun1.RunId);
        Assert.Equal(AgentRunStatus.Cancelled, closedRun1.Status);

        // 3. Start Run 2 immediately after cancelling Run 1.
        var run2 = await UnitChatTestHelpers.BeginReplyAsync(os, convId, "ino", EntryIds.Said("run-2").Value, Ct);
        Assert.Equal(run2.ReplyId, (await UnitChatTestHelpers.ReadThreadAsync(os, convId, ct: Ct)).Active?.RunId);

        // 4. Race #1 + #2 + #3: Late FailReply and late CompleteReply arrive for cancelled Run 1!
        //    - Run 1 MUST remain Cancelled (never Failed or Completed).
        //    - Run 2 MUST remain Running (never killed by Run 1's late FailReply).
        await UnitChatTestHelpers.FailReplyAsync(os, convId, run1.ReplyId, "The run was interrupted.", Ct);
        await UnitChatTestHelpers.CompleteReplyAsync(os, convId, run1.ReplyId, Ct);

        var afterLateCallbacks = await UnitChatTestHelpers.ReadThreadAsync(os, convId, ct: Ct);
        Assert.NotNull(afterLateCallbacks.Active);
        Assert.Equal(run2.ReplyId, afterLateCallbacks.Active!.RunId);
        Assert.Equal(AgentRunStatus.Cancelled, Assert.Single(afterLateCallbacks.Runs, r => r.RunId == run1.ReplyId).Status);
        Assert.Empty(afterLateCallbacks.Entries.OfType<Said>());

        // 5. Run 2 completes cleanly.
        await UnitChatTestHelpers.StreamDeltaAsync(os, convId, run2.ReplyId, "Fresh reply", Ct);
        await UnitChatTestHelpers.CompleteReplyAsync(os, convId, run2.ReplyId, Ct);
        var finalView = await UnitChatTestHelpers.ReadThreadAsync(os, convId, ct: Ct);
        Assert.Null(finalView.Active);
        Assert.Equal(AgentRunStatus.Cancelled, Assert.Single(finalView.Runs, r => r.RunId == run1.ReplyId).Status);
        Assert.Equal(AgentRunStatus.Completed, Assert.Single(finalView.Runs, r => r.RunId == run2.ReplyId).Status);
        Assert.Equal("Fresh reply", Assert.Single(finalView.Entries.OfType<Said>()).Text);
    }

    [Fact]
    public async Task StopBeforeBeginReplyTombstonesPendingSayRunAndPreventsLateStart()
    {
        var start = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(NoSecretsRedactor.Instance)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .BuildServiceProvider();

        await using var os = TestHost.Local(o =>
        {
            o.Start = start;
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        })
        .Register<ConversationNeuron>()
        .Register<BrainMemoryNeuron>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var convId = ChatDefaults.ThreadId(OwnerBrain, "conversations/pre-stop");
        var runId = await UnitChatTestHelpers.SayThreadAsync(os, convId, "Cancel me before router arrives", startTurn: false, ct: Ct);
        Assert.NotNull(runId);

        await os.Activate(convId);
        _ = os.Runtime.TryGetMountedNeuron(convId, out var mounted);
        var neuron = UnwrapNeuron<ConversationNeuron>(mounted);
        SetPendingRun(neuron, runId!);

        await UnitChatTestHelpers.StopThreadAsync(os, convId, Ct);

        var outcome = await neuron.ExecuteTurnDeduplicatedAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/pre-stop", "Cancel me before router arrives", EntryIds.Said(runId!).Value),
            Ct);

        Assert.False(outcome.Succeeded);
        Assert.Null(outcome.Error);

        var view = await UnitChatTestHelpers.ReadThreadAsync(os, convId, ct: Ct);
        Assert.Null(view.Active);
        var recorded = Assert.Single(view.Runs);
        Assert.Equal(runId, recorded.RunId);
        Assert.Equal(AgentRunStatus.Cancelled, recorded.Status);
        Assert.Null(recorded.Error);
        Assert.Single(view.Entries.OfType<Said>()); // Only user's Said entry, zero assistant reply
    }

    [Fact]
    public async Task StopDuringStreamingAgentTurnLoopPreservesCancelledStatusInsteadOfTurnFailed()
    {
        var chunkStreamed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holdAfterChunk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        GatedStreamingLlmNeuron.ChunkStreamed = chunkStreamed;
        GatedStreamingLlmNeuron.HoldAfterChunk = holdAfterChunk;

        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(NoSecretsRedactor.Instance)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .BuildServiceProvider();

        await using var os = TestHost.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        })
        .Register<ConversationNeuron>()
        .Register<BrainMemoryNeuron>()
        .Register<GatedStreamingLlmNeuron>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var convId = ChatDefaults.ThreadId(OwnerBrain, "conversations/stream-cancel");
        var runId = await UnitChatTestHelpers.SayThreadAsync(os, convId, "Stream and stop", startTurn: false, ct: Ct);

        await os.Activate(convId);
        _ = os.Runtime.TryGetMountedNeuron(convId, out var mounted);
        var neuron = UnwrapNeuron<ConversationNeuron>(mounted);
        Task<AgentTurnOutcome> turnTask;
        try
        {
            turnTask = neuron.ExecuteTurnDeduplicatedAsync(
                new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/stream-cancel", "Stream and stop", EntryIds.Said(runId!).Value),
                Ct);

            _ = await Task.WhenAny(chunkStreamed.Task, turnTask, Task.Delay(TimeSpan.FromSeconds(5), Ct));
            if (!chunkStreamed.Task.IsCompleted)
            {
                if (turnTask.IsCompleted)
                {
                    var early = await turnTask;
                    throw new InvalidOperationException($"Turn ended early: Succeeded={early.Succeeded}, Error={early.Error}");
                }
                throw new InvalidOperationException("Turn did not stream within 5s");
            }
            await UnitChatTestHelpers.StopThreadAsync(os, convId, Ct);

            var outcome = await turnTask.WaitAsync(TimeSpan.FromSeconds(5), Ct);
            Assert.False(outcome.Succeeded);
            Assert.Null(outcome.Error);
        }
        finally
        {
            holdAfterChunk.TrySetResult();
        }

        var view = await UnitChatTestHelpers.ReadThreadAsync(os, convId, ct: Ct);
        Assert.Null(view.Active);
        var closed = Assert.Single(view.Runs);
        Assert.Equal(AgentRunStatus.Cancelled, closed.Status);
        Assert.Null(closed.Error);
    }

    [Fact]
    public void TryFailWithStoppedByCallerTransitionsToCleanCancelledState()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var initial = new IntoChat.Modules.AI.Conversations.ConversationState();
        var (startedState, handle, preCancelled) = AgentRunLifecycle.Begin(
            initial, "run-stop", EntryIds.Said("run-stop"), "ino", now, traceId: null);
        Assert.False(preCancelled);

        var (next, applied) = AgentRunLifecycle.TryFail(startedState, handle.ReplyId, "Stopped by caller.", now.AddSeconds(1));
        Assert.True(applied);
        Assert.Null(next.ActiveRun);
        var closed = Assert.Single(next.Runs);
        Assert.Equal(AgentRunStatus.Cancelled, closed.Status);
        Assert.Null(closed.Error);
    }

    [Fact]
    public void SanitizeTurnErrorHidesOrleansTimeoutsAndNeuronDiagnostics()
    {
        Assert.Equal(
            "The assistant took too long to respond. Please try again.",
            AgentTurnHelpers.SanitizeTurnError("Response did not arrive on time in 00:00:30 for message: Request S127.0.0.1:11111"));

        Assert.Equal(
            "The assistant ran into a temporary error. Please try again.",
            AgentTurnHelpers.SanitizeTurnError("Method Invoke on neuron.host/ai.turn-engine is not marked IsAlwaysInterleave"));

        Assert.Equal(
            "Model not configured.",
            AgentTurnHelpers.SanitizeTurnError("Model not configured."));
    }

    [Neuron("ai.llm")]
    private sealed class GatedStreamingLlmNeuron : Neuron, ILLM
    {
        public static TaskCompletionSource? ChunkStreamed { get; set; }
        public static TaskCompletionSource? HoldAfterChunk { get; set; }

        public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
            => Task.FromResult(new ModelDescriptor("fake", "fake", "fake", "1", CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported));

        public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText("done")])], "stop", null, null, "fake"));

        public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new InferenceUpdate("assistant", [new AiText("First token ")], null, null, null, null, "fake");
            await Task.Yield();
            ChunkStreamed?.TrySetResult();
            if (HoldAfterChunk is { } hold)
            {
                await hold.Task.WaitAsync(cancellationToken);
            }
        }

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("done");

        public async IAsyncEnumerable<string> StreamAsync(string prompt, string? systemPrompt = null, ModelSelection? model = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "First token ";
            await Task.CompletedTask;
        }

        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("{}");
    }

    private static void SetPendingRun(ConversationNeuron neuron, string runId)
    {
        var turnCoordProp = typeof(ConversationNeuron).GetProperty("Coordinator",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var coordinator = turnCoordProp?.GetValue(neuron);
        Assert.NotNull(coordinator);
        var setPending = coordinator!.GetType().GetMethod("SetPendingRun",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(setPending);
        _ = setPending!.Invoke(coordinator, [runId]);
    }

    private static TNeuron UnwrapNeuron<TNeuron>(DigitalBrain.INeuron? mounted) where TNeuron : IntoChat.Neurons.Neuron
    {
        if (mounted is TNeuron direct) { return direct; }
        Assert.NotNull(mounted);
        var field = mounted!.GetType()
            .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .FirstOrDefault(f => typeof(IntoChat.Neurons.Neuron).IsAssignableFrom(f.FieldType));
        Assert.NotNull(field);
        return Assert.IsType<TNeuron>(field!.GetValue(mounted));
    }

    private sealed class NoSecretsRedactor : ISecretRedactor
    {
        public static NoSecretsRedactor Instance { get; } = new();
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
