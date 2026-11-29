using System.Diagnostics;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Conversations;

// The shared room's agent runs through the turn engine: Stop and its timeout end a hung model, and its writes interleave
// with the room's other writes without losing one.
public sealed class SharedRoomAgentTurnFacts
{
    private static readonly BrainId Host = new("alice");
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(10);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StopCancelsARoomTurnWhoseModelHangs()
    {
        var model = new GatedChatClient("never");
        await using var os = Start(model);
        using (os.Edge.Enter(os.Edge.Person("alice", "alice", Host)))
        {
            var room = await OpenRoom(os, "hung-stop");
            await room.Say("@Ino are you there?");
            await Until(async () => (await room.Read()).Active is not null);
            await model.Called.Task.WaitAsync(Within, Ct);

            await room.Stop();

            await Until(async () => (await room.Read()) is { Active: null, Runs.Length: > 0 });
            var view = await room.Read();
            Assert.Equal(AgentRunStatus.Cancelled, Assert.Single(view.Runs).Status);
            Assert.DoesNotContain(view.Entries.OfType<Said>(), static s => s.By is Participant.Assistant);
            Assert.True(model.SawCancellation);
        }
    }

    [Fact]
    public async Task ARoomTurnWhoseModelHangsEndsAtItsTimeoutAndTellsTheRoom()
    {
        var model = new GatedChatClient("never");
        await using var os = Start(model);
        using (os.Edge.Enter(os.Edge.Person("alice", "alice", Host)))
        {
            var room = await OpenRoom(os, "hung-timeout");
            await room.Seat("helper", new AgentDefinition { DisplayName = "Helper", Timeout = TimeSpan.FromMilliseconds(300) });
            await room.Say("@helper are you there?");

            await Until(async () => (await room.Read()) is { Active: null, Runs.Length: > 0 });
            var view = await room.Read();
            var run = Assert.Single(view.Runs);
            Assert.Equal(AgentRunStatus.Failed, run.Status);
            Assert.Equal(AgentFailure.TimedOut, run.Failure);
            var notice = Assert.Single(view.Entries.OfType<Said>(), static s => s.By is Participant.Assistant);
            Assert.Contains("could not reach a model", notice.Text, StringComparison.Ordinal);
            Assert.True(model.SawCancellation);
        }
    }

    [Fact]
    public async Task AReactionDuringARoomTurnAndTheRoomReplyAreBothKept()
    {
        var turns = new System.Collections.Concurrent.ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == AgentTelemetry.SourceName,
            Sample = static (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = turns.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);
        var model = new GatedChatClient("Here is the room reply.");
        await using var os = Start(model);
        using (os.Edge.Enter(os.Edge.Person("alice", "alice", Host)))
        {
            var room = await OpenRoom(os, "react-race");
            await room.Say("Lunch at noon?");
            var question = Assert.Single((await room.Read()).Entries.OfType<Said>()).Id;

            await room.Say("@Ino what do you think?");
            await model.Called.Task.WaitAsync(Within, Ct);

            // The reaction is written while the turn holds its run, and the reply is released while the reaction is in flight.
            var reacting = room.React(question, "👍");
            model.Release();
            await reacting;

            await Until(async () => (await room.Read()).Entries.OfType<Said>().Any(static s => s.By is Participant.Assistant));
            var view = await room.Read();
            var reacted = Assert.Single(view.Entries.OfType<Said>(), s => s.Id == question);
            Assert.Equal(["alice"], Assert.Single(reacted.Reactions!).Accounts);
            var reply = Assert.Single(view.Entries.OfType<Said>(), static s => s.By is Participant.Assistant);
            Assert.Equal("Here is the room reply.", reply.Text);
            Assert.True(reply.Sender?.RoomScoped);
            Assert.Null(view.Active);
            var run = Assert.Single(view.Runs);
            Assert.Equal(AgentRunStatus.Completed, run.Status);

            // The room turn is traced like any other agent turn; its span closes when the loop ends, just after the reply is written.
            await Until(() => Task.FromResult(turns.Any(a => a.GetTagItem("intochat.run.id") as string == run.RunId)));
            var turn = Assert.Single(turns, a => a.GetTagItem("intochat.run.id") as string == run.RunId);
            Assert.Equal("invoke_agent " + SharedRoomAgentPolicy.DefaultRoomAgentId, turn.DisplayName);
        }
    }

    private static async Task<IConversation> OpenRoom(TestOS os, string key)
    {
        var room = os.Get<IConversation>(new NeuronId(Host, IConversation.Type, "conversations/" + key));
        await room.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Room " + key);
        return room;
    }

    private static TestOS Start(IChatClient model)
    {
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(new NoSecrets())
            .AddSingleton<IAiCredentials>(new NoProviders())
            .AddSingleton(new NeuronSurface())
            .AddSingleton(model)
            .AddSingleton<ModelCatalog>()
            .AddSingleton(TimeProvider.System);
        services.AddOptions<AIOptions>();
        var sp = services.BuildServiceProvider();
        return TestOS.Local(options => options.Services = sp).Register<ConversationNeuron>();
    }

    private static async Task Until(Func<Task<bool>> condition)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Within)
        {
            if (await condition()) { return; }
            await Task.Delay(25, Ct);
        }
        Assert.True(await condition(), "The condition was not met in time.");
    }

    // Answers only once released; "never" is never released, so only cancellation ends the call.
    private sealed class GatedChatClient(string reply) : IChatClient
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool SawCancellation { get; private set; }

        public void Release() => _release.TrySetResult();

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Called.TrySetResult();
            try { await _release.Task.WaitAsync(cancellationToken); }
            catch (OperationCanceledException) { SawCancellation = true; throw; }
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken);
            foreach (var update in response.ToChatResponseUpdates()) { yield return update; }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class NoSecrets : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private sealed class NoProviders : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntegrationSnapshot { IntegrationId = integrationId, Status = IntegrationStatus.Unconfigured });
        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
