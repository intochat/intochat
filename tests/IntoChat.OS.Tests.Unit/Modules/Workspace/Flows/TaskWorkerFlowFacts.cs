using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using TaskStatus = IntoChat.OS.Modules.Apps.Tasks.TaskStatus;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

public sealed class TaskWorkerFlowFacts
{
    private static readonly BrainId Brain = new("local");

    public sealed record WorkerConvState(AgentDefinition? Seated, ConversationView? View)
    {
        public WorkerConvState() : this(null, null) { }
    }

    public interface IScriptedWorkerConversation : IConversation
    {
        Task<AgentDefinition?> SeatedDefinition();
    }

    [DigitalBrain.Neurons.Neuron(IConversation.Type)]
    public sealed class ScriptedWorkerConversation : DigitalBrain.Neurons.Neuron<WorkerConvState>, IScriptedWorkerConversation
    {
        public static string NextReply { get; set; } = """{"summary":"Done"}""";

        private ConversationId ConvId => ConversationId.Parse("main");

        public Task<AgentDefinition?> SeatedDefinition() => Task.FromResult(State.Seated);

        public Task Seat(string agentId, AgentDefinition definition)
            => Save(State with { Seated = definition }, new ConversationChanged(ConvId, 0));

        public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null) => Task.CompletedTask;

        public async Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
        {
            var run = new AgentRun("run-1", AgentRunStatus.Completed, text, Context.Time.GetUtcNow())
            {
                Reply = NextReply,
            };
            var view = new ConversationView(ConvId, 1, [], [], null, [run], false, []);
            await Save(State with { View = view }, new ConversationChanged(ConvId, 1));
            return run.RunId;
        }

        public Task<ConversationView> Read(long? sinceRevision = null)
            => Task.FromResult(State.View ?? new ConversationView(ConvId, 0, [], [], null, [], false, []));

        public Task Stop() => Task.CompletedTask;
        public Task<string> Regenerate(EntryId reply) => Task.FromResult(string.Empty);
        public Task Post(string text, string id, Visibility visibility = Visibility.Everyone) => Task.CompletedTask;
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

    [Fact]
    public void ResolveContracts_EnforcesNonEmptyLeastPrivilegeSubset()
    {
        var defaults = TaskWorkerFlow.ResolveContracts(null);
        Assert.NotEmpty(defaults);
        Assert.DoesNotContain(typeof(ITasks).FullName!, defaults);
        Assert.Contains(typeof(IFiles).FullName!, defaults);
        Assert.Contains(typeof(IEngineerRuns).FullName!, defaults);

        // Disallowed/privileged contracts (including ITasks) are stripped while allowed subset is preserved.
        var narrowed = TaskWorkerFlow.ResolveContracts([typeof(IFiles).FullName!, typeof(ITasks).FullName!, "IntoChat.OS.Modules.Apps.IUserSettings"]);
        Assert.Equal([typeof(IFiles).FullName!], narrowed);

        // Fail-closed: if all requested contracts are disallowed/unrecognized, return empty [] and NEVER widen to DefaultContracts.
        var disallowed = TaskWorkerFlow.ResolveContracts(["*/*", "IntoChat.OS.Modules.Identity.Contracts.Keys.IBrainKeys", typeof(ITasks).FullName!]);
        Assert.Empty(disallowed);
    }

    [Fact]
    public async Task TaskWorkerFlow_EquipsWorkerWithContracts_PausesOnPersonOnlyAsk_AndCompletesTask()
    {
        ScriptedWorkerConversation.NextReply = """
            {
              "ask": {
                "question": "Which branch should we target?",
                "options": ["master", "release/v2"],
                "recommendedIndex": 0
              },
              "artifacts": [
                { "kind": "pr", "label": "Wave 1A PR", "uri": "https://github.com/intochat/intochat/pull/999", "commitSha": "abc1234" }
              ]
            }
            """;

        await using var os = TestOS.Local();
        os.Register<TasksNeuron>()
            .Register<TaskWorkerFlow>()
            .Register<ScriptedWorkerConversation>();

        var tasks = os.Get<ITasks>(ITasks.Key(Brain));
        TaskRecord task;
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            task = await tasks.Create("Run migration", "Execute with least-privilege tools");
        }

        var flowKey = "worker-1";
        var flowId = new NeuronId(Brain, TaskWorkerFlow.Alias, flowKey);
        var starter = os.Get<IFlowStarter>(flowId);
        var innerJson = JsonSerializer.Serialize(
            new TaskWorkerInner
            {
                TaskId = task.TaskId,
                Goal = "Run migration safely",
                Contracts = [typeof(IFiles).FullName!, typeof(IEngineerRuns).FullName!],
            },
            TaskWorkerFlow.Json);

        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), Brain)))
        {
            await starter.StartFromJson("Run migration", "owner", null, innerJson);
        }

        await os.Idle();

        // 1. Worker agent was seated with the requested least-privilege Contracts subset (NOT empty, and without ITasks!).
        var workerConv = os.Get<IScriptedWorkerConversation>(new NeuronId(Brain, IConversation.Type, "flow-conv/" + flowKey));
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var seated = await workerConv.SeatedDefinition();
            Assert.NotNull(seated);
            Assert.Equal([typeof(IFiles).FullName!, typeof(IEngineerRuns).FullName!], seated!.Contracts);

            // 2. Flow paused at "ask" with a person-only multi-option ConfirmationPlan, and linked ITasks transitioned to NeedsYou.
            var pausedHead = await starter.Head();
            Assert.Equal(FlowStatus.Waiting, pausedHead.Status);

            var pausedTask = await tasks.Read(task.TaskId);
            Assert.Equal(TaskStatus.NeedsYou, pausedTask?.Status);
            Assert.Equal("Which branch should we target?", pausedTask?.PendingAsk?.Question);
            Assert.Equal($"task-ask:{flowKey}", pausedTask?.ConfirmationPlanId);
        }

        var waitingPlan = Assert.Single(os.Confirmations.Waiting);
        Assert.True(waitingPlan.Plan.RequiresPerson);
        Assert.Equal("Which branch should we target?", waitingPlan.Plan.Title);
        Assert.Equal(["master", "release/v2"], waitingPlan.Plan.Options);
        Assert.Equal(0, waitingPlan.Plan.RecommendedOptionIndex);

        // 3. Agent cannot spoof the person-only Ask answer.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            os.Confirmations.ResolveOption(waitingPlan.PlanId, 0, ConfirmationPrincipal.Agent("spoof")));

        // 4. Path A: Direct human Person answers via IConfirmationInbox.ResolveOption -> populates LastAnswer AND completes flow!
        await os.Confirmations.ChooseOption(waitingPlan.PlanId, 1);
        await os.Idle();

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var completedHead = await starter.Head();
            Assert.Equal(FlowStatus.Completed, completedHead.Status);

            var finalTask = await tasks.Read(task.TaskId);
            Assert.Equal(TaskStatus.Completed, finalTask?.Status);
            Assert.NotNull(finalTask?.LastAnswer);
            Assert.Equal(1, finalTask!.LastAnswer!.SelectedOptionIndex);
            Assert.Equal("release/v2", finalTask.LastAnswer.SelectedOption);
            Assert.Contains("release/v2", finalTask.Summary ?? "", StringComparison.Ordinal);
            Assert.Contains(finalTask.Artifacts, a => a.Kind == "pr" && a.Uri == "https://github.com/intochat/intochat/pull/999" && a.CommitSha == "abc1234");
        }
    }

    [Fact]
    public async Task TaskWorkerFlow_ResumesAndPopulatesLastAnswer_WhenAnsweredViaITasksAnswerAsk()
    {
        ScriptedWorkerConversation.NextReply = """
            {
              "ask": {
                "question": "Which region should we deploy?",
                "options": ["us-east", "eu-west"],
                "recommendedIndex": 0
              }
            }
            """;

        await using var os = TestOS.Local();
        os.Register<TasksNeuron>()
            .Register<TaskWorkerFlow>()
            .Register<ScriptedWorkerConversation>();

        var tasks = os.Get<ITasks>(ITasks.Key(Brain));
        TaskRecord task;
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            task = await tasks.Create("Deploy service", "Pick region");
        }

        const string flowKey = "worker-tasks-answer";
        var starter = os.Get<IFlowStarter>(new NeuronId(Brain, TaskWorkerFlow.Alias, flowKey));
        var innerJson = JsonSerializer.Serialize(
            new TaskWorkerInner { TaskId = task.TaskId, Goal = "Deploy service" },
            TaskWorkerFlow.Json);

        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), Brain)))
        {
            await starter.StartFromJson("Deploy service", "owner", null, innerJson);
        }

        await os.Idle();
        Assert.Single(os.Confirmations.Waiting);

        // Path B: Direct human Person answers via ITasks.AnswerAsk -> populates LastAnswer, withdraws confirmation, AND completes flow!
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var answered = await tasks.AnswerAsk(task.TaskId, "eu-west");
            Assert.Equal(TaskStatus.InProgress, answered.Status);
            Assert.Equal("eu-west", answered.LastAnswer?.SelectedOption);
        }

        await os.Idle();

        Assert.Empty(os.Confirmations.Waiting);
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var completedHead = await starter.Head();
            Assert.Equal(FlowStatus.Completed, completedHead.Status);

            var finalTask = await tasks.Read(task.TaskId);
            Assert.Equal(TaskStatus.Completed, finalTask?.Status);
            Assert.Equal(1, finalTask?.LastAnswer?.SelectedOptionIndex);
            Assert.Equal("eu-west", finalTask?.LastAnswer?.SelectedOption);
            Assert.Contains("eu-west", finalTask?.Summary ?? "", StringComparison.Ordinal);
        }
    }

    public sealed record TwoRunConvState(AgentRun[] Runs)
    {
        public TwoRunConvState() : this([]) { }
    }

    public interface ITwoRunConversation : IConversation
    {
        Task FinishRunB();
    }

    // Say starts run B, while the run an earlier ask started (A) ends on the same conversation before B shows in any read.
    [DigitalBrain.Neurons.Neuron(IConversation.Type)]
    public sealed class TwoRunConversation : DigitalBrain.Neurons.Neuron<TwoRunConvState>, ITwoRunConversation
    {
        private static ConversationId ConvId => ConversationId.Parse("main");

        public async Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
        {
            var earlier = new AgentRun("run-a", AgentRunStatus.Completed, "an earlier ask", Context.Time.GetUtcNow()) { Reply = """{"summary":"Stale reply from run A"}""" };
            await Save(State with { Runs = [earlier] }, new ConversationChanged(ConvId, 1));
            return "run-b";
        }

        public async Task FinishRunB()
        {
            var finished = new AgentRun("run-b", AgentRunStatus.Completed, "this ask", Context.Time.GetUtcNow()) { Reply = """{"summary":"Done by run B"}""" };
            await Save(State with { Runs = [.. State.Runs, finished] }, new ConversationChanged(ConvId, 2));
        }

        public Task<ConversationView> Read(long? sinceRevision = null)
            => Task.FromResult(new ConversationView(ConvId, State.Runs.Length, [], [], null, [.. State.Runs], false, []));

        public Task Seat(string agentId, AgentDefinition definition) => Task.CompletedTask;
        public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null) => Task.CompletedTask;
        public Task Stop() => Task.CompletedTask;
        public Task<string> Regenerate(EntryId reply) => Task.FromResult(string.Empty);
        public Task Post(string text, string id, Visibility visibility = Visibility.Everyone) => Task.CompletedTask;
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

    // The step waits on the run its Say returned (B): run A ending first is not taken for B, so the step neither takes A's reply
    // nor resumes until B itself ends.
    [Fact]
    public async Task AStepWaitingOnRunBIgnoresRunAEnding()
    {
        await using var os = TestOS.Local();
        os.Register<TasksNeuron>()
            .Register<TaskWorkerFlow>()
            .Register<TwoRunConversation>();

        var tasks = os.Get<ITasks>(ITasks.Key(Brain));
        TaskRecord task;
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            task = await tasks.Create("Reseat", "Two runs on one conversation");
        }

        var flowKey = "worker-two-runs";
        var starter = os.Get<IFlowStarter>(new NeuronId(Brain, TaskWorkerFlow.Alias, flowKey));
        var innerJson = JsonSerializer.Serialize(new TaskWorkerInner { TaskId = task.TaskId, Goal = "Finish on run B" }, TaskWorkerFlow.Json);
        using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), Brain)))
        {
            await starter.StartFromJson("Reseat", "owner", null, innerJson);
        }

        await os.Idle();

        var conversation = os.Get<ITwoRunConversation>(new NeuronId(Brain, IConversation.Type, "flow-conv/" + flowKey));
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            var waiting = await starter.Head();
            Assert.Equal(FlowStatus.Waiting, waiting.Status);
            var inner = JsonSerializer.Deserialize<TaskWorkerInner>(waiting.InnerJson, TaskWorkerFlow.Json)!;
            Assert.Equal("run-b", inner.RunId);
            Assert.Null(inner.Reply);

            await conversation.FinishRunB();
        }

        await os.Idle();

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Brain)))
        {
            Assert.Equal(FlowStatus.Completed, (await starter.Head()).Status);
            var finalTask = await tasks.Read(task.TaskId);
            Assert.Equal(TaskStatus.Completed, finalTask?.Status);
            Assert.Equal("Done by run B", finalTask?.Summary);
        }
    }
}
