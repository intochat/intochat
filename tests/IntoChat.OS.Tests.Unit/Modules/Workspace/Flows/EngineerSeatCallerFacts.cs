using System.Collections.Concurrent;
using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Flows;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// Whatever enters the run (the person's start, a person's ratification, the kernel resuming it), every seat turn runs for the run's
// own person, on behalf of them via the run's flow neuron; a run with no recorded person and no verified owner that is its stamped
// Owner seats nobody.
public sealed class EngineerSeatCallerFacts : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "intochat-seat-caller-" + Guid.NewGuid().ToString("N")[..8]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(_root)) { return; }
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private EngineerSpecialistHost Host(string runKey, EngineerSpecialistScript? script = null, Action<IServiceCollection>? more = null, bool probe = true)
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, runKey));
        var host = EngineerSpecialistHost.Start(script ?? new EngineerSpecialistScript(runKey), new(workTree, new EngineerSpecialistHost.GreenBuild(), new EngineerSpecialistHost.GreenLive(),
            More: services =>
            {
                if (probe) { services.AddSingleton(new AgentStepOptions { ConversationType = CallerProbeConversation.Alias }); }
                more?.Invoke(services);
            }));
        host.Os.Register<CallerProbeConversation>();
        return host;
    }

    [Fact]
    public async Task AfterTheKernelRatifiesThePlanTheSeatIsSaidTheGoalForTheRunsPersonViaTheFlow()
    {
        await using var host = Host("caller01");
        var flowId = await host.Start("Add Multiply to Calculator", requireRatification: true);
        var paused = await host.Settled(flowId);
        Assert.StartsWith("plan:ratify:", paused.ConfirmationPlanId, StringComparison.Ordinal);
        var run = await host.Run(flowId);
        Assert.Equal("owner", run.ActsForPrincipal);
        Assert.Equal("owner", run.ActsForAccount);
        Assert.Empty(CallerProbeConversation.Seen("caller01"));

        // The kernel, not the person, enters the run to ratify it: the seat still acts for the run's person.
        using (host.Os.Edge.Enter(host.Os.Edge.Kernel(EngineerSpecialistHost.Brain)))
        {
            await host.Os.Get<IEngineerFlow>(NeuronId.Parse(flowId)).RatifyPlan(ratifiedBy: "kernel");
        }

        await host.Settled(flowId);
        var seen = CallerProbeConversation.Seen("caller01");
        Assert.Contains(seen, static c => c.Method == nameof(IConversation.Seat));
        var said = Assert.Single(seen, static c => c.Method == nameof(IConversation.Say));
        Assert.Equal(nameof(Actor.Person), said.Actor);
        Assert.Equal("owner", said.ForPrincipal);
        Assert.Equal("owner", said.ForAccount);
        Assert.Equal(flowId, said.Via);
        Assert.True(said.Inside);
        Assert.All(seen, c =>
        {
            Assert.Equal("owner", c.ForPrincipal);
            Assert.Equal(flowId, c.Via);
        });
    }

    [Fact]
    public async Task TheSeatsToolCallsActAsTheAgentOfTheRunsPersonOnTheSeatsConversation()
    {
        var script = new EngineerSpecialistScript("caller02")
            .Call("neurons_context", new { })
            .Done("I know who I act for.");
        await using var host = Host("caller02", script, probe: false);

        var flowId = await host.Start("Add Multiply to Calculator", requireRatification: true);
        await host.Settled(flowId);
        using (host.Os.Edge.Enter(host.Os.Edge.Kernel(EngineerSpecialistHost.Brain)))
        {
            await host.Os.Get<IEngineerFlow>(NeuronId.Parse(flowId)).RatifyPlan(ratifiedBy: "kernel");
        }

        var ended = await host.Settled(flowId);
        script.Script.ShouldBeFinished();
        var context = Assert.Single(host.Results("neurons_context"));
        Assert.Contains("\"actor\":\"Agent\"", context, StringComparison.Ordinal);
        Assert.Contains("\"actsFor\":\"owner\"", context, StringComparison.Ordinal);
        Assert.Contains($"\"conversation\":\"{EngineerSpecialist.SeatConversation(EngineerSpecialistHost.Brain, "caller02", 0)}\"", context, StringComparison.Ordinal);
        Assert.Equal(FlowStatus.Failed, ended.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunWithNoRecordedPersonWhoseVerifiedOwnerIsNotItsStampedOwnerSeatsNobody(bool identityHosted)
    {
        // Started by the kernel, the run records no person (as a run stored before the record did) and its stamped Owner is "kernel".
        // The brain's verified owner is "owner", who is not that Owner, so nobody is acted for.
        var identity = OwnerIdentity.For(EngineerSpecialistHost.Brain.Value, principal: "owner", account: "owner");
        await using var host = Host(identityHosted ? "legacy01" : "legacy02", more: services =>
        {
            if (identityHosted) { services.AddSingleton(identity); }
        });
        var runKey = identityHosted ? "legacy01" : "legacy02";

        string flowId;
        using (host.Os.Edge.Enter(host.Os.Edge.Kernel(EngineerSpecialistHost.Brain)))
        {
            flowId = await host.Flows.Start(IEngineerRuns.EngineerFlow, "Legacy run", null,
                System.Text.Json.JsonSerializer.Serialize(new { runId = runKey, repository = "os", goal = "Add Multiply to Calculator" }, EngineerFlow.Json), Ct, flowId: runKey);
        }

        var ended = await host.Settled(flowId);

        Assert.Equal(FlowStatus.Failed, ended.Status);
        Assert.Contains("has no person to act for (its owner is 'kernel')", ended.Detail, StringComparison.Ordinal);
        var run = await host.Run(flowId);
        Assert.Null(run.ActsForPrincipal);
        Assert.Empty(CallerProbeConversation.Seen(runKey));
        Assert.Equal(identityHosted ? 1 : 0, OwnerIdentity.Asked(identity));
    }

    internal sealed record SeenCaller(string Method, string Actor, string? ForPrincipal, string? ForAccount, string? Via, bool Inside);

    internal interface ICallerProbeDriver
    {
        Task Finish(string runId, string text);
    }

    public sealed record CallerProbeState(long Revision = 0, AgentRun? Active = null, AgentRun[]? Runs = null)
    {
        public CallerProbeState() : this(0, null, []) { }
    }

    // A seat conversation that records the stamped caller of every Seat and Say and ends each run at once with no model turn.
    [DigitalBrain.Neurons.Neuron(Alias)]
    internal sealed class CallerProbeConversation : DigitalBrain.Neurons.Neuron<CallerProbeState>, IConversation, ICallerProbeDriver
    {
        public const string Alias = "test.caller-probe-conversation";

        private static readonly ConcurrentDictionary<string, List<SeenCaller>> SeenByRun = new(StringComparer.Ordinal);

        // The callers seen on the seats of one run, in order.
        public static IReadOnlyList<SeenCaller> Seen(string runKey)
        {
            var seen = SeenByRun.Where(e => e.Key.StartsWith(EngineerSpecialist.ConversationPrefix + runKey + "/", StringComparison.Ordinal)).SelectMany(static e => e.Value);
            lock (SeenByRun) { return [.. seen]; }
        }

        private ConversationId ConvId => ConversationId.Parse(Id.Key.Replace('/', '-'));

        private void Record(string method)
        {
            var caller = Context.Caller;
            var seen = new SeenCaller(method, caller?.Actor.GetType().Name ?? "none", caller?.For?.Principal, caller?.For?.Account, caller?.Via?.ToString(), caller?.Inside == true);
            lock (SeenByRun) { SeenByRun.GetOrAdd(Id.Key, static _ => []).Add(seen); }
        }

        public Task Seat(string agentId, AgentDefinition definition)
        {
            Record(nameof(Seat));
            return Task.CompletedTask;
        }

        public async Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
        {
            Record(nameof(Say));
            var runId = Guid.NewGuid().ToString("N");
            var revision = State.Revision + 1;
            await Save(State with { Revision = revision, Active = new AgentRun(runId, AgentRunStatus.Running, text, DateTimeOffset.UtcNow) }, new ConversationChanged(ConvId, revision));
            Context.Defer(() => Context.Get<ICallerProbeDriver>(Id).Finish(runId, text));
            return runId;
        }

        public async Task Finish(string runId, string text)
        {
            var now = DateTimeOffset.UtcNow;
            var revision = State.Revision + 1;
            await Save(
                State with { Revision = revision, Active = null, Runs = [.. State.Runs ?? [], new AgentRun(runId, AgentRunStatus.Completed, text, now, now, Reply: "Done.")] },
                new ConversationChanged(ConvId, revision));
        }

        public Task<ConversationView> Read(long? sinceRevision = null)
            => Task.FromResult(new ConversationView(ConvId, State.Revision, [], [], State.Active, [.. State.Runs ?? []], false, []));

        public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null) => Task.CompletedTask;
        public Task Stop() => Task.CompletedTask;
        public Task<string> Regenerate(EntryId reply) => Task.FromResult(string.Empty);
        public Task Invite(AccountId friend, BrainId? friendBrain = null, DigitalBrain.Components.Role role = DigitalBrain.Components.Role.Editor) => Task.CompletedTask;
        public Task Pin(string screenType, string screenKey = "default") => Task.CompletedTask;
        public Task<DigitalBrain.Units.PublishedView> Act(string screenType, string screenKey, DigitalBrain.UI.Command command) => throw new NotSupportedException();
        public Task Here() => Task.CompletedTask;
        public Task Leave() => Task.CompletedTask;
        public Task React(EntryId target, string emoji, bool remove = false) => Task.CompletedTask;
        public Task Edit(EntryId target, string text) => Task.CompletedTask;
        public Task Delete(EntryId target) => Task.CompletedTask;
        public Task Post(string text, string id, Visibility visibility = Visibility.Everyone) => Task.CompletedTask;
        public Task ReplyTurn(string runId, string text, string? agentId = null) => Task.CompletedTask;
        public Task Voiced(string heard, string reply, ModelId model, string id) => Task.CompletedTask;
    }

    // An identity that knows one brain's verified owner and nothing else, and counts how often it was asked.
    public class OwnerIdentity : DispatchProxy
    {
        private string _brain = "";
        private Account? _owner;
        private int _asked;

        public static IIdentityClient For(string brain, string principal, string account)
        {
            var client = Create<IIdentityClient, OwnerIdentity>();
            var self = (OwnerIdentity)(object)client;
            self._brain = brain;
            self._owner = new Account { AccountId = account, Name = principal, OwnerPrincipalId = principal };
            return client;
        }

        public static int Asked(IIdentityClient client) => Volatile.Read(ref ((OwnerIdentity)(object)client)._asked);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IIdentityClient.OwnerOfBrain):
                    Interlocked.Increment(ref _asked);
                    return Task.FromResult(string.Equals((string?)args![0], _brain, StringComparison.Ordinal) ? _owner : null);
                case nameof(IIdentityClient.Membership):
                    return Task.FromResult<Member?>(string.Equals((string?)args![0], _brain, StringComparison.Ordinal) && string.Equals((string?)args[1], _owner!.OwnerPrincipalId, StringComparison.Ordinal)
                        ? new Member { PrincipalId = _owner.OwnerPrincipalId, AccountId = _owner.AccountId, BrainId = _brain, Role = MemberRole.Owner, DisplayName = _owner.Name }
                        : null);
                default:
                    throw new NotSupportedException($"{targetMethod?.Name} is not part of this fact.");
            }
        }
    }
}
