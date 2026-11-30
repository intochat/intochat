using DigitalBrain;
using DigitalBrain.Flows;
using DigitalBrain.Rules;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Support.Fakes.AI;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Flows;

// The engineering door (IEngineerRuns): it starts a run through the flows index, reads it, and passes a ratification or a
// candidate choice to the run, carrying the caller on. The flows index itself offers none of these. The run's workbench answers
// only the run's own seats.
public sealed class EngineerRunsFacts : IDisposable
{
    private readonly EngineerRunsKit _kit = new("eng-runs");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _kit.Dispose();

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task An_agent_starts_a_run_through_the_door_and_a_person_promotes_another_candidate(NeuronRuntimeKind kind)
    {
        var (_, _, workTree) = _kit.CreateRepository("door-" + kind);
        // Two seats, one after another: each implements its own candidate.
        var specialist = EngineerRunsKit.ImplementsMultiply("door01", candidates: 2);
        await using var fixture = new EngineerRunsKit.Fixture(workTree, new EngineerRunsKit.CountingBuildVerifier(), new EngineerRunsKit.ScriptedLiveVerifier(), specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        EngineerRunSummary started;
        using (runtime.As(Who.Agent, conversation: "ino/conversations/main"))
        {
            started = await runs.StartEngineerRun(
                new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", ParallelInstances: 2, RunId: "door01"),
                Ct);
        }

        Assert.True(started.Ok, started.SummaryText);
        Assert.Equal($"{runtime.Brain.Value}/flow.engineer/door01", started.FlowId);

        using var person = runtime.As(Who.Person);
        var waiting = await EngineerRunsKit.Settled(flows, started.FlowId);
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(waiting, specialist));
        specialist.Script.ShouldBeFinished();

        // The index recorded the caller that came through the door, not the door; the seats act for the person behind it.
        Assert.Equal("ino/conversations/main", waiting.Conversation);
        Assert.Equal("person", waiting.Owner);
        Assert.False(string.IsNullOrWhiteSpace(waiting.App));
        var run = await EngineerRunsKit.Run(runtime, started.FlowId);
        Assert.Equal("person", run.ActsForPrincipal);
        Assert.Equal(2, run.SeatRunIds.Count(static id => id.Length > 0));
        Assert.All(run.Instances, static i => Assert.Equal(EngineerSpecialist.Ready, i.Status));

        // No id reads the brain's latest engineering run.
        var latest = await runs.InspectEngineerRun(null, Ct);
        Assert.Equal(started.FlowId, latest.FlowId);
        Assert.Equal(EngineerFlow.ApprovalGate, latest.CurrentStage);
        Assert.Equal(2, latest.Instances.Length);
        Assert.Equal(0, latest.SelectedCandidateIndex);
        Assert.NotEqual(latest.Instances[0].CommitSha, latest.Instances[1].CommitSha);

        // Promoting the other candidate rebinds the approval to its commit; the first candidate's plan is withdrawn.
        var promoted = await runs.SelectEngineerCandidate(started.FlowId, 1, Ct);
        Assert.Equal(1, promoted.SelectedCandidateIndex);
        var promotedSha = promoted.Instances.Single(static i => i.InstanceIndex == 1).CommitSha;
        Assert.EndsWith(":" + promotedSha, promoted.ConfirmationPlanId!, StringComparison.Ordinal);
        var pending = Assert.Single((await EngineerRunsKit.Inbox(runtime).Read()).Pending);
        Assert.Equal(promoted.ConfirmationPlanId, pending.PlanId);

        // Ino's own conversation is not a seat of this run: its workbench refuses it and nothing changes.
        using (runtime.As(Who.Agent, conversation: "ino/conversations/main"))
        {
            var workbench = runtime.Get<IEngineerWorkbench>(FlowTypeFacts.Id(started.FlowId));
            var refused = await Assert.ThrowsAnyAsync<Exception>(() => workbench.RequestApproval(0, Ct));
            Assert.Contains("only this run's own Engineer conversation calls its workbench", refused.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal(1, (await runs.InspectEngineerRun(started.FlowId, Ct)).SelectedCandidateIndex);
        await flows.Cancel(started.FlowId, "test cleanup", Ct);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_person_ratifies_the_plan_through_the_door_and_only_then_the_seat_works(NeuronRuntimeKind kind)
    {
        var (_, _, workTree) = _kit.CreateRepository("ratify-" + kind);
        var specialist = EngineerRunsKit.ImplementsMultiply("ratify01");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, new EngineerRunsKit.CountingBuildVerifier(), new EngineerRunsKit.ScriptedLiveVerifier(), specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(
            new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "ratify01", RequirePlanRatification: true),
            Ct);
        Assert.True(started.Ok, started.SummaryText);

        // The run drafted its plan and waits in work for a person; no seat has been said anything.
        var drafted = await EngineerRunsKit.Settled(flows, started.FlowId);
        Assert.True(drafted is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.Work }, EngineerRunsKit.Describe(drafted, specialist));
        Assert.Equal("plan:ratify:ratify01", drafted.ConfirmationPlanId);
        var awaiting = await runs.InspectEngineerRun(started.FlowId, Ct);
        Assert.True(awaiting.AwaitingPlanRatification);
        Assert.Empty(specialist.Script.Calls);
        Assert.DoesNotContain((await EngineerRunsKit.Run(runtime, started.FlowId)).SeatRunIds, static id => id.Length > 0);

        var ratified = await runs.RatifyEngineerPlan(started.FlowId, ct: Ct);
        Assert.Equal("person", ratified.RatifiedPlan?.RatifiedBy);

        var waiting = await FlowTypeFacts.Eventually(
            () => flows.Read(started.FlowId, Ct),
            static v => v is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate } or { Status: FlowStatus.Failed or FlowStatus.Completed });
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(waiting, specialist));
        specialist.Script.ShouldBeFinished();
        Assert.False((await runs.InspectEngineerRun(started.FlowId, Ct)).AwaitingPlanRatification);
        await flows.Cancel(started.FlowId, "test cleanup", Ct);
    }

    [Fact]
    public async Task The_door_refuses_a_run_of_another_brain_and_reports_a_brain_without_runs()
    {
        var (_, _, workTree) = _kit.CreateRepository("none");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, new EngineerRunsKit.CountingBuildVerifier(), new EngineerRunsKit.ScriptedLiveVerifier());
        await using var runtime = await fixture.Start(NeuronRuntimeKind.TestOS, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));

        var none = await runs.InspectEngineerRun(null, Ct);
        Assert.False(none.Ok);
        Assert.Contains("No IntoChat-Engineer (flow.engineer) run was found", none.SummaryText, StringComparison.Ordinal);

        var foreign = new NeuronId(new BrainId("someone-else"), IEngineerRuns.EngineerFlow, "x").ToString();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => runs.SelectEngineerCandidate(foreign, 0, Ct));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => runs.RatifyEngineerPlan(foreign, ct: Ct));
    }
}
