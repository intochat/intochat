using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

public sealed class SquadTasksFanOutFacts
{
    private static readonly BrainId Brain = new("local");
    private static readonly Actor.Person Owner = new("owner", "owner");

    public sealed record FanOutConvState(string[] Posts)
    {
        public FanOutConvState() : this([]) { }
    }

    public interface IRecordingConversation : IConversation
    {
        Task<string[]> Posts();
    }

    // Serves both the squad room (records what workers post back) and each worker's own flow conversation (answers its prompt).
    [DigitalBrain.Neurons.Neuron(IConversation.Type)]
    public sealed class RecordingConversation : DigitalBrain.Neurons.Neuron<FanOutConvState>, IRecordingConversation
    {
        private ConversationId ConvId => ConversationId.Parse(Id.Key.Split('/')[^1]);

        public Task<string[]> Posts() => Task.FromResult(State.Posts);

        private readonly SemaphoreSlim _gate = new(1, 1);

        // IConversation.Post interleaves, so concurrent worker reports serialize here as the real conversation does with its run gate.
        public async Task Post(string text, string id, Visibility visibility = Visibility.Everyone)
        {
            await _gate.WaitAsync();
            try { await Save(State with { Posts = [.. State.Posts, text] }, new ConversationChanged(ConvId, State.Posts.Length + 1)); }
            finally { _gate.Release(); }
        }

        public Task<ConversationView> Read(long? sinceRevision = null)
        {
            var reply = new AgentRun("run-1", AgentRunStatus.Completed, "go", Context.Time.GetUtcNow()) { Reply = """{"summary":"Done"}""" };
            return Task.FromResult(new ConversationView(ConvId, 1, [], [], null, [reply], false, [])
            {
                TrustPosture = Id.Key.Contains("room", StringComparison.Ordinal) ? ThreadTrustPosture.CrossBrainShared : ThreadTrustPosture.OwnerTrusted,
            });
        }

        public Task Seat(string agentId, AgentDefinition definition) => Task.CompletedTask;
        public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null) => Task.CompletedTask;
        public async Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
        {
            await Save(State, new ConversationChanged(ConvId, 1));
            return "run-1";
        }
        public Task Stop() => Task.CompletedTask;
        public Task<string> Regenerate(EntryId reply) => Task.FromResult(string.Empty);
        public Task ReplyTurn(string runId, string text, string? agentId = null) => Task.CompletedTask;
        public Task Voiced(string heard, string reply, ModelId model, string id) => Task.CompletedTask;
        public Task Invite(AccountId friend, BrainId? friendBrain = null, DigitalBrain.Components.Role role = DigitalBrain.Components.Role.Editor) => Task.CompletedTask;
        public Task Pin(string screenType, string screenKey = "default") => Task.CompletedTask;
        public Task<DigitalBrain.Units.PublishedView> Act(string screenType, string screenKey, DigitalBrain.UI.Command command) => throw new NotSupportedException();
        public Task Here() => Task.CompletedTask;
        public Task Leave() => Task.CompletedTask;
        public Task React(EntryId target, string emoji, bool remove = false) => Task.CompletedTask;
        public Task Edit(EntryId target, string text) => Task.CompletedTask;
        public Task Delete(EntryId target) => Task.CompletedTask;
    }

    private static TestOS Os()
    {
        var os = TestOS.Local();
        os.Register<TasksNeuron>()
            .Register<TaskWorkerFlow>()
            .Register<FlowsNeuron>()
            .Register<SquadTasksNeuron>()
            .Register<RecordingConversation>();
        return os;
    }

    private static ISquadTasks SquadTasks(TestOS os) => os.Get<ISquadTasks>(new NeuronId(Brain, "squad.tasks", ISquadTasks.DefaultKey));

    [Fact]
    public async Task ALeadFansOutParallelWorkersThatEachReportBackIntoTheRoom()
    {
        await using var os = Os();
        SquadFanOut fanOut;
        using (os.Edge.Enter(os.Edge.Agent(Owner, Brain, "local/conversations/squad-alpha")))
        {
            fanOut = await SquadTasks(os).FanOut(
            [
                new SquadTaskRequest("Draft API", "Draft the API surface"),
                new SquadTaskRequest("Write tests", "Write the facts"),
                new SquadTaskRequest("Review docs", "Review the docs page"),
            ]);
        }

        Assert.Equal("squad-alpha", fanOut.ConversationId);
        Assert.Equal(3, fanOut.Started.Length);
        Assert.Equal(3, fanOut.Started.Select(static s => s.FlowId).Distinct(StringComparer.Ordinal).Count());

        await os.Idle();

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var board = await os.Get<ITasks>(ITasks.Key(Brain)).List();
            foreach (var started in fanOut.Started)
            {
                var task = Assert.Single(board, t => t.TaskId == started.TaskId);
                Assert.Equal("squad-alpha", task.ConversationId);
                Assert.Equal(started.FlowId, task.FlowId);
                Assert.Equal(TaskStatus.Completed, task.Status);
            }

            var posts = await os.Get<IRecordingConversation>(new NeuronId(Brain, IConversation.Type, "conversations/squad-alpha")).Posts();
            Assert.Equal(3, posts.Length);
            Assert.All(posts, static p => Assert.Contains("completed: Done", p, StringComparison.Ordinal));
            Assert.Contains(posts, static p => p.Contains("Draft API", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task FanOutRefusesACallWithoutAStampedConversationTooManyTasksAndASharedRoom()
    {
        await using var os = Os();
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SquadTasks(os).FanOut([new SquadTaskRequest("t", "g")]));
        }

        using (os.Edge.Enter(os.Edge.Agent(Owner, Brain, "local/conversations/squad-alpha")))
        {
            var tooMany = Enumerable.Range(0, ISquadTasks.MaxParallel + 1).Select(static i => new SquadTaskRequest($"t{i}", "g")).ToArray();
            await Assert.ThrowsAsync<ArgumentException>(() => SquadTasks(os).FanOut(tooMany));
            await Assert.ThrowsAsync<ArgumentException>(() => SquadTasks(os).FanOut([new SquadTaskRequest("t", " ")]));
        }

        using (os.Edge.Enter(os.Edge.Agent(Owner, Brain, "local/conversations/room-shared")))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SquadTasks(os).FanOut([new SquadTaskRequest("t", "g")]));
        }

        using (os.Edge.Enter(os.Edge.Agent(Owner, Brain, "other-brain/conversations/squad-alpha")))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SquadTasks(os).FanOut([new SquadTaskRequest("t", "g")]));
        }

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            Assert.Empty(await os.Get<ITasks>(ITasks.Key(Brain)).List());
        }
    }
}
