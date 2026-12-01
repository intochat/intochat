using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Conversations;

public sealed class SquadRoutingFacts
{
    private static readonly BrainId Brain = new("owner");

    private sealed class NoOpSecretRedactor : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private sealed class NoOpAiCredentials : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntegrationSnapshot { IntegrationId = integrationId, Status = IntegrationStatus.Unconfigured });
        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class PingPongChatClient(Func<IEnumerable<ChatMessage>, ChatOptions?, string> responder) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, responder(messages, options))));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var text = responder(messages, options);
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task SquadRoutesMentionToSpecialist_DefaultsToLead_AndCapsHandoffLoopAtMaxDepthThree()
    {
        // Each agent mentions the other to attempt an infinite ping-pong loop; maxDepth = 3 must stop it at 3 turns!
        var client = new PingPongChatClient((messages, options) =>
        {
            var sys = (options?.Instructions ?? "") + "\n" + string.Concat(messages.Where(m => m.Role == ChatRole.System).Select(m => m.Text));
            return sys.Contains("CODER_PERSONA", StringComparison.Ordinal)
                ? "Coder done, handing off to @architect"
                : "Architect done, handing off to @coder";
        });

        var sc = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(new NoOpSecretRedactor())
            .AddSingleton<IAiCredentials>(new NoOpAiCredentials())
            .AddSingleton(new NeuronSurface())
            .AddSingleton<IChatClient>(client)
            .AddSingleton<ModelCatalog>()
            .AddSingleton(TimeProvider.System);
        sc.AddOptions<AIOptions>();
        var services = sc.BuildServiceProvider();

        await using var os = TestOS.Local(options => options.Services = services)
            .Register<ConversationNeuron>();

        var convId = new NeuronId(Brain, IConversation.Type, "conversations/squad-1");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var conv = os.Get<IConversation>(convId);
            await conv.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, "Engineering Squad", leadAgentId: "architect");
            await conv.Seat("architect", new AgentDefinition { DisplayName = "Architect", Instructions = "ARCHITECT_PERSONA" });
            await conv.Seat("coder", new AgentDefinition { DisplayName = "Coder", Instructions = "CODER_PERSONA" });

            // Explicit @coder mention routes first turn to coder, then coder -> @architect -> @coder, stopping at maxDepth = 3.
            await conv.Say("@coder please implement the feature");
            await os.Idle();

            var view = await conv.Read();
            var replies = view.Entries.OfType<Said>().Where(static s => s.By is Participant.Assistant).ToArray();
            Assert.Equal(SharedRoomAgentPolicy.MaxSquadHandoffDepth, replies.Length);
            Assert.Equal(["coder", "architect", "coder"], replies.Select(static r => ((Participant.Assistant)r.By).AgentId));
        }
    }

    private sealed class GatedHandoffChatClient(
        TaskCompletionSource turn2Started,
        TaskCompletionSource<bool> turn2Cancelled) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Coder done, handing off to @architect")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var sys = (options?.Instructions ?? "") + "\n" + string.Concat(messages.Where(m => m.Role == ChatRole.System).Select(m => m.Text));
            if (sys.Contains("CODER_PERSONA", StringComparison.Ordinal))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Coder done, handing off to @architect");
                yield break;
            }

            turn2Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                turn2Cancelled.TrySetResult(true);
                throw;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task Stop_CancelsInFlightSquadHandoffTurn2()
    {
        var turn2Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var turn2Cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new GatedHandoffChatClient(turn2Started, turn2Cancelled);

        var sc = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(new NoOpSecretRedactor())
            .AddSingleton<IAiCredentials>(new NoOpAiCredentials())
            .AddSingleton(new NeuronSurface())
            .AddSingleton<IChatClient>(client)
            .AddSingleton<ModelCatalog>()
            .AddSingleton(TimeProvider.System);
        sc.AddOptions<AIOptions>();
        var services = sc.BuildServiceProvider();

        await using var os = TestOS.Local(options => options.Services = services)
            .Register<ConversationNeuron>();

        var convId = new NeuronId(Brain, IConversation.Type, "conversations/squad-cancel");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var conv = os.Get<IConversation>(convId);
            await conv.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, "Engineering Squad", leadAgentId: "architect");
            await conv.Seat("architect", new AgentDefinition { DisplayName = "Architect", Instructions = "ARCHITECT_PERSONA" });
            await conv.Seat("coder", new AgentDefinition { DisplayName = "Coder", Instructions = "CODER_PERSONA" });

            await conv.Say("@coder start work");
            await turn2Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            await conv.Stop();
            Assert.True(await turn2Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

            await os.Idle();
            var view = await conv.Read();
            var replies = view.Entries.OfType<Said>().Where(static s => s.By is Participant.Assistant).ToArray();
            var singleReply = Assert.Single(replies);
            Assert.Equal("coder", ((Participant.Assistant)singleReply.By).AgentId);
        }
    }

    private sealed class MilestoneGate
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // Holds the first turn's milestone, which the conversation records after the turn's scope has ended and before it hands off.
    [Neuron(ISessionJournal.NeuronType)]
    private sealed class GatedSessionJournal(MilestoneGate gate) : Neuron, ISessionJournal
    {
        public async Task<SessionJournalBlock> RecordMilestone(SessionMilestone milestone)
        {
            gate.Entered.TrySetResult();
            await gate.Release.Task;
            return new SessionJournalBlock();
        }

        public Task<SessionReturningView> ReadReturningView(string? todayDate = null) => Task.FromResult(new SessionReturningView());
        public Task<SessionJournalBlock> OpenSession(string? conversationId = null, string? goal = null, string? projectBrief = null, string? date = null) => Task.FromResult(new SessionJournalBlock());
        public Task<SessionJournalBlock> FinalizeSession(int? sessionNumber = null, string? date = null, string[]? openThreads = null) => Task.FromResult(new SessionJournalBlock());
        public Task<SessionJournalDay?> ReadDay(string? date = null) => Task.FromResult<SessionJournalDay?>(null);
        public Task<string[]> ListDates() => Task.FromResult<string[]>([]);
    }

    // The coder hands off to the architect; the architect answers, after the test releases it when a hold is given.
    private sealed class HeldArchitectChatClient(TaskCompletionSource? hold) : IChatClient
    {
        public TaskCompletionSource Answering { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var sys = (options?.Instructions ?? "") + "\n" + string.Concat(messages.Where(m => m.Role == ChatRole.System).Select(m => m.Text));
            if (sys.Contains("CODER_PERSONA", StringComparison.Ordinal))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Coder done, handing off to @architect");
                yield break;
            }

            Answering.TrySetResult();
            if (hold is not null) { await hold.Task.WaitAsync(cancellationToken); }
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Architect answered.");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Say_AdmittedWhileATurnHandsOff_IsNotOverwrittenByTheHandOffRun(bool ownerRunStillAnswering)
    {
        var ct = TestContext.Current.CancellationToken;
        var architectHold = ownerRunStillAnswering ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        var client = new HeldArchitectChatClient(architectHold);
        var gate = new MilestoneGate();

        var sc = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(new NoOpSecretRedactor())
            .AddSingleton<IAiCredentials>(new NoOpAiCredentials())
            .AddSingleton(new NeuronSurface())
            .AddSingleton<IChatClient>(client)
            .AddSingleton<ModelCatalog>()
            .AddSingleton(gate)
            .AddSingleton(TimeProvider.System);
        sc.AddOptions<AIOptions>();
        var services = sc.BuildServiceProvider();

        await using var os = TestOS.Local(options => options.Services = services)
            .Register<ConversationNeuron>()
            .Register<AgentContextNeuron>()
            .Register<GatedSessionJournal>();

        var convId = new NeuronId(Brain, IConversation.Type, "conversations/squad-handoff-gap");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var conv = os.Get<IConversation>(convId);
            await conv.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, "Engineering Squad", leadAgentId: "architect");
            await conv.Seat("architect", new AgentDefinition { DisplayName = "Architect", Instructions = "ARCHITECT_PERSONA" });
            await conv.Seat("coder", new AgentDefinition
            {
                DisplayName = "Coder",
                Instructions = "CODER_PERSONA",
                Contexts = ["context/session.journal"],
            });

            var settledRuns = new System.Collections.Concurrent.ConcurrentQueue<string>();
            await using var listening = await os.ClusterListeners.Listen<TurnSettled>("handoff-gap", (_, signal, _) =>
            {
                settledRuns.Enqueue(signal.RunId);
                return Task.CompletedTask;
            });

            // The coder's turn commits and is about to hand off to the architect; the owner speaks in that gap.
            var first = await conv.Say("@coder start work");
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            var second = await conv.Say("@architect a new question");

            if (architectHold is not null)
            {
                // The owner's run is still answering when the coder's turn reaches its hand-off.
                await client.Answering.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
                gate.Release.TrySetResult();
                // The hand-off decision follows the coder's settled signal at once; a hand-off that took over shows within this wait.
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (!settledRuns.Contains(first) && DateTime.UtcNow < deadline) { await Task.Delay(10, ct); }
                Assert.Contains(first, settledRuns);
                deadline = DateTime.UtcNow.AddMilliseconds(500);
                while (DateTime.UtcNow < deadline && (await conv.Read()).Active?.RunId == second) { await Task.Delay(20, ct); }
                Assert.Equal(second, (await conv.Read()).Active?.RunId);
                architectHold.TrySetResult();
            }
            else
            {
                // The owner's run has answered before the coder's turn reaches its hand-off: the hand-off must not follow it.
                await WaitUntil(() => settledRuns.Contains(second), ct);
                Assert.Equal(second, (await conv.Read()).Runs[^1].RunId);
                gate.Release.TrySetResult();
                await WaitUntil(() => settledRuns.Contains(first), ct);
            }
            await os.Idle();

            var view = await conv.Read();
            Assert.Null(view.Active);
            Assert.Equal(AgentRunStatus.Completed, Assert.Single(view.Runs, run => run.RunId == first).Status);
            Assert.Equal(AgentRunStatus.Completed, Assert.Single(view.Runs, run => run.RunId == second).Status);
            // The owner's run answered once; the hand-off yielded to it instead of replacing it or following it.
            var replies = view.Entries.OfType<Said>().Where(static s => s.By is Participant.Assistant).ToArray();
            Assert.Equal(["coder", "architect"], replies.Select(static r => ((Participant.Assistant)r.By).AgentId));
            Assert.Equal(2, view.Runs.Length);
        }
    }

    // Holds the masking of one message, so the owner's Say sits between its idle check and its admission.
    private sealed class HeldSecretRedactor(string held) : ISecretRedactor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<string?> Redact(string? text, CancellationToken cancellationToken)
        {
            if (text is not null && text.Contains(held, StringComparison.Ordinal))
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return text;
        }

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    [Fact]
    public async Task Say_MaskingWhileATurnHandsOff_IsRefusedAsBusyAndLeavesTheHandOffRun()
    {
        var ct = TestContext.Current.CancellationToken;
        var architectHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new HeldArchitectChatClient(architectHold);
        var gate = new MilestoneGate();
        var redactor = new HeldSecretRedactor("HELD_MESSAGE");

        var sc = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(redactor)
            .AddSingleton<IAiCredentials>(new NoOpAiCredentials())
            .AddSingleton(new NeuronSurface())
            .AddSingleton<IChatClient>(client)
            .AddSingleton<ModelCatalog>()
            .AddSingleton(gate)
            .AddSingleton(TimeProvider.System);
        sc.AddOptions<AIOptions>();
        var services = sc.BuildServiceProvider();

        await using var os = TestOS.Local(options => options.Services = services)
            .Register<ConversationNeuron>()
            .Register<AgentContextNeuron>()
            .Register<GatedSessionJournal>();

        var convId = new NeuronId(Brain, IConversation.Type, "conversations/squad-handoff-masking");
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var conv = os.Get<IConversation>(convId);
            await conv.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, "Engineering Squad", leadAgentId: "architect");
            await conv.Seat("architect", new AgentDefinition { DisplayName = "Architect", Instructions = "ARCHITECT_PERSONA" });
            await conv.Seat("coder", new AgentDefinition
            {
                DisplayName = "Coder",
                Instructions = "CODER_PERSONA",
                Contexts = ["context/session.journal"],
            });

            // The coder's turn commits and is about to hand off; the owner's message passes the idle check and is being masked.
            var first = await conv.Say("@coder start work");
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            var held = conv.Say("@architect HELD_MESSAGE");
            await redactor.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

            // The hand-off fires while the owner's message is masked, and its run is answering.
            gate.Release.TrySetResult();
            await client.Answering.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            var handoff = (await conv.Read()).Active?.RunId;
            Assert.NotNull(handoff);
            Assert.NotEqual(first, handoff);

            // The owner's message is refused as busy: it neither replaces the hand-off run nor starts beside it.
            redactor.Release.TrySetResult();
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => held.WaitAsync(TimeSpan.FromSeconds(10), ct));
            Assert.Contains("active run", refused.Message, StringComparison.Ordinal);
            Assert.Equal(handoff, (await conv.Read()).Active?.RunId);

            architectHold.TrySetResult();
            await os.Idle();

            var view = await conv.Read();
            Assert.Null(view.Active);
            Assert.Equal([first, handoff], view.Runs.Select(static run => run.RunId));
            Assert.All(view.Runs, static run => Assert.Equal(AgentRunStatus.Completed, run.Status));
            var replies = view.Entries.OfType<Said>().Where(static s => s.By is Participant.Assistant).ToArray();
            Assert.Equal(["coder", "architect"], replies.Select(static r => ((Participant.Assistant)r.By).AgentId));
            Assert.DoesNotContain(view.Entries.OfType<Said>(), static s => s.Text.Contains("HELD_MESSAGE", StringComparison.Ordinal));
        }
    }

    private static async Task WaitUntil(Func<bool> condition, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline) { await Task.Delay(10, ct); }
        Assert.True(condition());
    }
}
