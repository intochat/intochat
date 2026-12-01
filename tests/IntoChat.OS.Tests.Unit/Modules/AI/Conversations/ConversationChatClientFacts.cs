using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Signals.Watch;
using DigitalBrain.Testing;
using IntoChat.OS.Kernel.DevUI;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Conversations;

// The one conversation-turn follower: Say returns the run it started, and ConversationChatClient (voice and DevUI) follows that run.
public sealed class ConversationChatClientFacts
{
    private static readonly BrainId Owner = new("owner");
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(10);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SayReturnsTheRunItStartedAndTheSameRunOnAMessageIdRepeat()
    {
        await using var os = Start(new StreamingChatClient("Hi."));
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Owner)))
        {
            var conversation = os.Get<IConversation>(new NeuronId(Owner, IConversation.Type, IConversation.KeyOf(ConversationId.New())));
            await conversation.Seat("ino", new AgentDefinition { Instructions = "x" });

            var runId = await conversation.Say("hello", messageId: "m-1");

            Assert.False(string.IsNullOrEmpty(runId));
            var said = Assert.Single((await conversation.Read()).Entries.OfType<Said>(), static s => s.By is Participant.Human);
            Assert.Equal(EntryIds.Said(runId!), said.Id);
            await Until(async () => (await conversation.Read()) is { Active: null } view && view.Runs.Any(r => r.RunId == runId));

            Assert.Equal(runId, await conversation.Say("hello", messageId: "m-1"));
            var after = await conversation.Read();
            Assert.Single(after.Entries.OfType<Said>(), static s => s.By is Participant.Human);
            Assert.Equal(runId, Assert.Single(after.Runs).RunId);
        }
    }

    [Fact]
    public async Task SayInASharedThreadReturnsNoRunEvenWhenItsAgentAnswers()
    {
        await using var os = Start(new StreamingChatClient("Room reply."));
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Owner)))
        {
            var room = os.Get<IConversation>(new NeuronId(Owner, IConversation.Type, "conversations/room-say"));
            await room.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Room");

            Assert.Null(await room.Say("Lunch at noon?"));
            Assert.Null(await room.Say("@Ino what do you think?"));

            // The room agent's run starts and ends, and no caller of the shared Say learned its id.
            await Until(async () => (await room.Read()) is { Active: null, Runs.Length: > 0 });
        }
    }

    // DevUI resolves the caller's current conversation through the session list and streams one turn through the shared client.
    [Fact]
    public async Task DevUiStreamsOneTurnThroughTheSharedClient()
    {
        var model = new SteppedChatClient("one ", "two ", "three");
        await using var os = Start(model);
        os.Register<ThreadDirectoryNeuron>();
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Owner)))
        {
            var threads = os.Get<IThreadDirectory>(new NeuronId(Owner, Threads.Type, IThreadDirectory.DefaultKey));
            var convId = "c-" + new string('d', 32);
            await threads.Open(convId);
            var key = await DevUIHosting.ConversationKey(Owner, threads);
            Assert.Equal(new NeuronId(Owner, IConversation.Type, IConversation.KeyOf(ConversationId.Parse(convId))), key);

            var conversation = os.Get<IConversation>(key);
            await conversation.Seat("ino", new AgentDefinition { Instructions = "devui" });
            using var client = ConversationChatClient.PerTurn(_ => Task.FromResult<(IConversation, ISignalWatch)>((conversation, new TestOsWatch(os, key))));

            // The model produces each chunk only after DevUI has the one before, so each chunk is its own update while the run is
            // active. A model that ran ahead would let the client's Read heal several chunks into one update, which is correct but not streaming.
            var updates = new List<string>();
            var turn = client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi from devui")], cancellationToken: Ct).GetAsyncEnumerator(Ct);
            await using (turn)
            {
                for (var chunk = 0; chunk < 3; chunk++)
                {
                    model.Next();
                    Assert.True(await turn.MoveNextAsync().AsTask().WaitAsync(Within, Ct));
                    updates.Add(turn.Current.Text);
                }
                Assert.False(await turn.MoveNextAsync().AsTask().WaitAsync(Within, Ct));
            }

            Assert.Equal(["one ", "two ", "three"], updates);
            var said = (await conversation.Read()).Entries.OfType<Said>().ToArray();
            Assert.Equal(["hi from devui", "one two three"], said.Select(static s => s.Text));
        }
    }

    [Fact]
    public async Task TheCurrentConversationIsMainWhenTheSessionListHasNone()
    {
        await using var os = Start(new StreamingChatClient("unused"));
        os.Register<ThreadDirectoryNeuron>();
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Owner)))
        {
            var threads = os.Get<IThreadDirectory>(new NeuronId(Owner, Threads.Type, IThreadDirectory.DefaultKey));
            Assert.Equal(
                new NeuronId(Owner, IConversation.Type, IConversation.KeyOf(ConversationId.Parse("main"))),
                await DevUIHosting.ConversationKey(Owner, threads));
        }
    }

    // The run's tool calls reach voice as TalkTool events and DevUI as reasoning updates; another run's calls reach neither.
    [Fact]
    public async Task ToolCallsOfTheRunAreTalkToolEventsAndReasoningUpdates()
    {
        var conversation = new ScriptedToolConversation();
        var watch = new ScriptedSignalWatch();
        var emitted = new List<TalkTool>();

        using var chat = new ConversationChatClient(conversation, watch, (tool, _) =>
        {
            emitted.Add(tool);
            return Task.CompletedTask;
        });

        conversation.OnSay = () =>
        {
            var now = DateTimeOffset.UtcNow;
            var agent = new Participant.Assistant("ino");
            var run = new AgentRun("r1", AgentRunStatus.Running, "search", now);
            conversation.SetState(
                revision: 2,
                active: run,
                entries: [new Called(EntryIds.Call("r1", "c1"), agent, now, "web_search", "{}")]);
            watch.Emit(new ConversationChanged(ConversationId.Parse("main"), 2));

            conversation.SetState(
                revision: 3,
                active: run,
                entries:
                [
                    new Returned(EntryIds.Result("r1", "c1"), agent, now, "web_search", "{\"ok\":true}", Ok: true, Card: null),
                    new Called(EntryIds.Call("r1", "c2"), agent, now, "web_read", "{}"),
                    new Returned(EntryIds.Result("r1", "c2"), agent, now, "web_read", "offline", Ok: false, Card: null),
                    new Called(EntryIds.Call("r0", "c9"), agent, now, "other_tool", "{}"),
                ]);
            watch.Emit(new ConversationChanged(ConversationId.Parse("main"), 3));

            conversation.SetState(
                revision: 4,
                active: null,
                entries: [new Said(EntryIds.Reply("r1"), agent, now, "Found it.")],
                runs: [run with { Status = AgentRunStatus.Completed, Reply = "Found it." }]);
            watch.Emit(new ConversationChanged(ConversationId.Parse("main"), 4));
        };

        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "search")], cancellationToken: Ct))
        {
            updates.Add(update);
        }

        Assert.Equal("Found it.", string.Concat(updates.Select(static u => u.Text)));
        Assert.Equal(
            [
                new TalkTool("c1", "web_search", "running", "Web search"),
                new TalkTool("c1", "web_search", "done", "Web search"),
                new TalkTool("c2", "web_read", "running", "Web read"),
                new TalkTool("c2", "web_read", "failed", "Web read"),
            ],
            emitted);
        var reasoning = updates.SelectMany(static u => u.Contents).OfType<TextReasoningContent>().Select(static r => r.Text);
        Assert.Equal(["Using web_search {}", "Using web_read {}", "web_read failed: offline"], reasoning);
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
        var os = TestOS.Local(options => options.Services = sp);
        os.Register(typeof(AIModule).Assembly);
        return os;
    }

    private static async Task Until(Func<Task<bool>> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < Within)
        {
            if (await condition()) { return; }
            await Task.Delay(25, Ct);
        }
        Assert.True(await condition(), "The condition was not met in time.");
    }

    // The signals one neuron publishes on a TestOS, as the brain's ISignalWatch delivers them.
    private sealed class TestOsWatch(TestOS os, NeuronId source) : ISignalWatch
    {
        public async IAsyncEnumerable<T> On<T>(object neuron, Func<Task> onSubscribed, [EnumeratorCancellation] CancellationToken cancellationToken = default) where T : Signal
        {
            var channel = Channel.CreateUnbounded<T>();
            await using var listening = await os.ClusterListeners.Listen<T>("watch-" + Guid.NewGuid().ToString("N"), (publisher, signal, _) =>
            {
                if (publisher == source) { channel.Writer.TryWrite(signal); }
                return Task.CompletedTask;
            });
            await onSubscribed();
            await foreach (var signal in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return signal;
            }
        }
    }

    private sealed class StreamingChatClient(params string[] chunks) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(chunks))));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var chunk in chunks)
            {
                await Task.Yield();
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => serviceType.IsInstanceOfType(this) ? this : null;
        public void Dispose() { }
    }

    // A streaming model that yields each chunk only when the test calls Next, so the run cannot get ahead of what the client has followed.
    private sealed class SteppedChatClient(params string[] chunks) : IChatClient
    {
        private readonly SemaphoreSlim _next = new(0);

        public void Next() => _next.Release();

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(chunks))));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var chunk in chunks)
            {
                await _next.WaitAsync(cancellationToken);
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => serviceType.IsInstanceOfType(this) ? this : null;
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

    private sealed class ScriptedSignalWatch : ISignalWatch
    {
        private readonly Channel<ConversationChanged> _changed = Channel.CreateUnbounded<ConversationChanged>();

        public void Emit(ConversationChanged signal) => _changed.Writer.TryWrite(signal);

        public async IAsyncEnumerable<TSignal> On<TSignal>(
            object target,
            Func<Task> onReady,
            [EnumeratorCancellation] CancellationToken cancellationToken = default) where TSignal : Signal
        {
            if (onReady is not null)
            {
                await onReady();
            }

            if (typeof(TSignal) == typeof(ConversationChanged))
            {
                await foreach (var item in _changed.Reader.ReadAllAsync(cancellationToken))
                {
                    yield return (TSignal)(object)item;
                }

                yield break;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        public IAsyncEnumerable<TSignal> On<TSignal>(
            object target,
            CancellationToken cancellationToken = default) where TSignal : Signal
            => On<TSignal>(target, static () => Task.CompletedTask, cancellationToken);
    }

    private sealed class ScriptedToolConversation : IConversation
    {
        private readonly Queue<(long Revision, AgentRun? Active, ConversationEntry[] Entries, AgentRun[] Runs)> _snapshots = new();
        private long _revision;
        private AgentRun? _active;
        private ConversationEntry[] _entries = [];
        private AgentRun[] _runs = [];

        public Action? OnSay { get; set; }

        public void SetState(long revision, AgentRun? active, ConversationEntry[] entries, AgentRun[]? runs = null)
        {
            _snapshots.Enqueue((revision, active, entries, runs ?? []));
        }

        public Task<ConversationView> Read(long? since = null)
        {
            if (since is not null && _snapshots.Count > 0)
            {
                var next = _snapshots.Dequeue();
                _revision = next.Revision;
                _active = next.Active;
                _entries = next.Entries;
                _runs = next.Runs;
            }

            return Task.FromResult(new ConversationView(
                ConversationId.Parse("main"),
                _revision,
                [new Participant.Human(new AccountId("local")), new Participant.Assistant("ino")],
                _entries,
                _active,
                _runs,
                false,
                []));
        }

        public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null) => Task.CompletedTask;

        public Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
        {
            _revision = 1;
            OnSay?.Invoke();
            return Task.FromResult<string?>("r1");
        }

        public Task Pin(string screenType, string screenKey = "default") => Task.CompletedTask;
        public Task<DigitalBrain.Units.PublishedView> Act(string screenType, string screenKey, DigitalBrain.UI.Command command) => throw new NotSupportedException();
        public Task Here() => Task.CompletedTask;
        public Task Leave() => Task.CompletedTask;
        public Task React(EntryId target, string emoji, bool remove = false) => Task.CompletedTask;
        public Task Edit(EntryId target, string text) => Task.CompletedTask;
        public Task Delete(EntryId target) => Task.CompletedTask;

        public Task<string> Regenerate(EntryId entry) => Task.FromResult(string.Empty);
        public Task Invite(AccountId account, DigitalBrain.BrainId? friendBrain = null, DigitalBrain.Components.Role role = DigitalBrain.Components.Role.Editor) => Task.CompletedTask;
        public Task Stop() => Task.CompletedTask;
        public Task Seat(string agentId, AgentDefinition definition) => Task.CompletedTask;
        public Task Post(string text, string id, Visibility visibility = Visibility.Everyone) => Task.CompletedTask;
        public Task ReplyTurn(string runId, string text, string? agentId = null) => Task.CompletedTask;
        public Task Voiced(string heard, string spoken, ModelId model, string id) => Task.CompletedTask;
    }
}
