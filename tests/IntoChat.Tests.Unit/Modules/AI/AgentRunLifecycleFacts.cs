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
using IntoChat.Tests.Support.Chat;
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
        var conv = TestChatThread.For(os, new NeuronId(OwnerBrain, ChatDefaults.ThreadNeuronType, "conversations/race-guard"));
        await conv.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, "Ino", "ino");

        // 1. Start Run 1 and stream a partial chunk.
        var run1 = await conv.BeginReply("ino", EntryIds.Said("run-1").Value, Ct);
        await conv.StreamDelta(run1.ReplyId, "Partial answer", Ct);

        // 2. User stops Run 1 -> status becomes Cancelled.
        await conv.Stop();
        var afterStop = await conv.Read();
        Assert.Null(afterStop.Active);
        var closedRun1 = Assert.Single(afterStop.Runs);
        Assert.Equal(run1.ReplyId, closedRun1.RunId);
        Assert.Equal(AgentRunStatus.Cancelled, closedRun1.Status);

        // 3. Start Run 2 immediately after cancelling Run 1.
        var run2 = await conv.BeginReply("ino", EntryIds.Said("run-2").Value, Ct);
        Assert.Equal(run2.ReplyId, (await conv.Read()).Active?.RunId);

        // 4. Race #1 + #2 + #3: Late FailReply and late CompleteReply arrive for cancelled Run 1!
        //    - Run 1 MUST remain Cancelled (never Failed or Completed).
        //    - Run 2 MUST remain Running (never killed by Run 1's late FailReply).
        await conv.FailReply(run1.ReplyId, "The run was interrupted.", Ct);
        await conv.CompleteReply(run1.ReplyId, ct: Ct);

        var afterLateCallbacks = await conv.Read();
        Assert.NotNull(afterLateCallbacks.Active);
        Assert.Equal(run2.ReplyId, afterLateCallbacks.Active!.RunId);
        Assert.Equal(AgentRunStatus.Cancelled, Assert.Single(afterLateCallbacks.Runs, r => r.RunId == run1.ReplyId).Status);
        Assert.Empty(afterLateCallbacks.Entries.OfType<Said>());

        // 5. Run 2 completes cleanly.
        await conv.StreamDelta(run2.ReplyId, "Fresh reply", Ct);
        await conv.CompleteReply(run2.ReplyId, ct: Ct);
        var finalView = await conv.Read();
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
        .Register<MemoryNeuron>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var convId = ChatDefaults.ThreadId(OwnerBrain, "conversations/pre-stop");
        var conv = TestChatThread.For(os, convId);
        var runId = await conv.Say("Cancel me before router arrives", startTurn: false, ct: Ct);
        Assert.NotNull(runId);

        await conv.Stop(Ct);

        await os.Activate(convId);
        _ = os.Runtime.TryGetMountedNeuron(convId, out var mounted);
        var neuron = Assert.IsType<ConversationNeuron>(mounted);
        var outcome = await neuron.ExecuteTurnDeduplicatedAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/pre-stop", "Cancel me before router arrives", EntryIds.Said(runId!).Value),
            Ct);

        Assert.False(outcome.Succeeded);
        Assert.Null(outcome.Error);

        var view = await conv.Read();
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
        .Register<MemoryNeuron>()
        .Register<GatedStreamingLlmNeuron>();

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var convId = ChatDefaults.ThreadId(OwnerBrain, "conversations/stream-cancel");
        var conv = TestChatThread.For(os, convId);
        var runId = await conv.Say("Stream and stop", startTurn: false, ct: Ct);

        await os.Activate(convId);
        _ = os.Runtime.TryGetMountedNeuron(convId, out var mounted);
        var neuron = Assert.IsType<ConversationNeuron>(mounted);
        var turnTask = neuron.ExecuteTurnDeduplicatedAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/stream-cancel", "Stream and stop", EntryIds.Said(runId!).Value),
            Ct);

        await chunkStreamed.Task.WaitAsync(Ct);
        await conv.Stop();

        var outcome = await turnTask.WaitAsync(Ct);
        Assert.False(outcome.Succeeded);
        Assert.Null(outcome.Error);

        var view = await conv.Read();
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

    private sealed class NoSecretsRedactor : ISecretRedactor
    {
        public static NoSecretsRedactor Instance { get; } = new();
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
