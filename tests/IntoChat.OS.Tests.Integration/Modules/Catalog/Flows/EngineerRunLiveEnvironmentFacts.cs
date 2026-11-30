using DigitalBrain.Flows;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Support.Fakes.AI;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Flows;

// live-verify needs a running system to check the change against. Where there is none, the specialist's verify_live records that
// the candidate waits, the approval stays refused, and the run does not throw its work away: when the seats end it waits on work and
// at each recheck (EngineerFlow.LiveEnvironmentRecheck) says to the seat again to verify live.
public sealed class EngineerRunLiveEnvironmentFacts : IDisposable
{
    private static readonly string VerifyLive = EngineerSpecialistScript.Workbench + "verify_live";
    private static readonly string RequestApproval = EngineerSpecialistScript.Workbench + "request_approval";

    private readonly EngineerRunsKit _kit = new("eng-live");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _kit.Dispose();

    // The product's own verifier with nothing configured: no candidate host and no live endpoint. Its answer is the real one.
    private static EngineerLiveReport NoEnvironment()
    {
        using var verifier = new EngineerLiveVerifier();
        return verifier.VerifyLiveAsync(Path.GetTempPath(), "goal", ["code/Calculator.cs"], Ct).GetAwaiter().GetResult();
    }

    // The seat's first turn: it implements, finds no live environment, is refused approval and ends.
    private static EngineerSpecialistScript FindsNoEnvironment(string runKey)
        => new EngineerSpecialistScript(runKey)
            .WriteFile(0, "code/Calculator.cs", EngineerRunsKit.Multiply(0)).Commit(0, "Added Multiply.").Build(0).VerifyLive(0).SelfReview(0)
            .RequestApproval(0)
            .Done("Live verification has nothing to check against yet.");

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task Without_a_live_environment_the_run_waits_on_work_and_never_passes_the_gate_unchecked(NeuronRuntimeKind kind)
    {
        var (_, _, workTree) = _kit.CreateRepository("wait-" + kind);
        var build = new EngineerRunsKit.CountingBuildVerifier();
        var live = new EngineerRunsKit.ScriptedLiveVerifier { Answer = NoEnvironment };
        var specialist = FindsNoEnvironment("live01");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, live, specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "live01"), Ct);
        Assert.True(started.Ok, started.SummaryText);
        var waiting = await LiveWait(runtime, flows, started.FlowId, specialist);

        // The seat read that live-verify waits, and its approval was refused by the live gate. Nothing was skipped, nobody was asked.
        Assert.StartsWith("live-verify waits on candidate 0", Note(Assert.Single(specialist.Results(VerifyLive))), StringComparison.Ordinal);
        Assert.Contains("live verification has not run for the head commit", Assert.Single(specialist.Results(RequestApproval)), StringComparison.Ordinal);
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.Work, WaitingFor: WaitReason.External }, EngineerRunsKit.Describe(waiting, specialist));
        Assert.Equal($"engineer:seats:live01", waiting.ConfirmationPlanId);
        Assert.DoesNotContain(EngineerFlow.Work, waiting.Done);
        Assert.Equal(1, live.Calls);
        Assert.Empty((await EngineerRunsKit.Inbox(runtime).Read()).Pending);

        // Nothing is lost while it waits: the worktree and the commit are there, the build passed, and the candidate is not failed.
        var parked = await EngineerRunsKit.Run(runtime, started.FlowId);
        var candidate = parked.SelectedInstance!;
        Assert.True(Directory.Exists(candidate.Lease!.TreePath));
        Assert.NotNull(candidate.Commit);
        Assert.True(candidate.Build?.Succeeded);
        Assert.Null(candidate.Live);
        Assert.True(candidate.LiveEnvironmentMissing);
        Assert.Null(candidate.FailureDetail);
        Assert.Null(parked.WorkFailure);
        Assert.Equal(EngineerFlow.Work, (await runs.InspectEngineerRun(started.FlowId, Ct)).CurrentStage);

        // A person who resumes the wait does not pass the gate unchecked: the approval gate refuses the unverified commit.
        await flows.Resume(started.FlowId, EngineerFlow.Work, WaitOutcome.Arrived, Ct);
        var ended = await EngineerRunsKit.Settled(flows, started.FlowId);
        Assert.True(ended.Status == FlowStatus.Failed, EngineerRunsKit.Describe(ended, specialist));
        Assert.Contains("live verification has not run for the head commit", ended.Detail, StringComparison.Ordinal);
        Assert.Equal(1, live.Calls);
        Assert.Equal(1, build.Calls);
        Assert.Empty((await EngineerRunsKit.Inbox(runtime).Read()).Pending);
    }

    // The recheck is a reminder of the flow; the in-memory runtime's clock can be moved past it, a silo's cannot in a test.
    [Fact]
    public async Task At_each_recheck_the_seat_verifies_live_again_and_a_live_pass_goes_on_to_approval()
    {
        var (_, _, workTree) = _kit.CreateRepository("recheck");
        var build = new EngineerRunsKit.CountingBuildVerifier();
        var live = new EngineerRunsKit.ScriptedLiveVerifier { Answer = NoEnvironment };
        var specialist = FindsNoEnvironment("live02")
            // First recheck: still nothing to check against.
            .VerifyLive(0).RequestApproval(0).Done("Still no live environment.")
            // Second recheck: the environment answers.
            .VerifyLive(0).RequestApproval(0).Done("Live verification passed.");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, live, specialist);
        await using var runtime = await fixture.Start(NeuronRuntimeKind.TestOS, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "live02"), Ct);
        await LiveWait(runtime, flows, started.FlowId, specialist);
        var firstSeatRun = (await EngineerRunsKit.Run(runtime, started.FlowId)).SeatRunIds[0];

        // The wait runs out: the seat is said to again, still finds nothing, and the run waits again with the gate closed.
        await Recheck(runtime);
        await FlowTypeFacts.Eventually(() => flows.Read(started.FlowId, Ct), _ => specialist.Results(RequestApproval).Count >= 2);
        await LiveWait(runtime, flows, started.FlowId, specialist, waits: 2);
        Assert.Equal(2, live.Calls);
        var rechecked = await EngineerRunsKit.Run(runtime, started.FlowId);
        Assert.NotEqual(firstSeatRun, rechecked.SeatRunIds[0]);
        Assert.Contains(
            await runtime.Signals<FlowStep>(FlowTypeFacts.Id(started.FlowId), Ct),
            static step => step is { Step: EngineerFlow.Work, Outcome: StepOutcome.Started } && (step.Detail ?? "").StartsWith("Live recheck: said to the seat of candidate 0 again.", StringComparison.Ordinal));

        // The environment answers at the next recheck: the same commit is live-verified and offered, without building again.
        live.Answer = EngineerRunsKit.ScriptedLiveVerifier.Green;
        await Recheck(runtime);
        var atGate = await EngineerRunsKit.Settled(flows, started.FlowId);
        Assert.True(atGate is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(atGate, specialist));
        specialist.Script.ShouldBeFinished();
        Assert.Contains(EngineerFlow.Work, atGate.Done);
        Assert.Equal(3, live.Calls);
        Assert.Equal(1, build.Calls);
        var verified = (await EngineerRunsKit.Run(runtime, started.FlowId)).SelectedInstance!;
        Assert.True(verified.Live?.Succeeded);
        Assert.False(verified.LiveEnvironmentMissing);
        Assert.EndsWith(":" + verified.Commit!.Commit.Value, atGate.ConfirmationPlanId, StringComparison.Ordinal);

        await flows.Cancel(started.FlowId, "test cleanup", Ct);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_live_check_that_ran_and_failed_still_fails_the_run(NeuronRuntimeKind kind)
    {
        var (_, _, workTree) = _kit.CreateRepository("fail-" + kind);
        var live = new EngineerRunsKit.ScriptedLiveVerifier
        {
            Answer = static () => new EngineerLiveReport(false, true, false, true, 0, 1, 0, 0,
                [new EngineerLiveProbe("mcp-behavioral-probe", "mcp", false, 500, "The changed app answered 500.")], [], "LiveVerify=False · MCP probe failed."),
        };
        var specialist = EngineerRunsKit.ImplementsMultiply("live03");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, new EngineerRunsKit.CountingBuildVerifier(), live, specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "live03"), Ct);
        var failed = await EngineerRunsKit.Settled(flows, started.FlowId);

        Assert.True(failed.Status == FlowStatus.Failed, EngineerRunsKit.Describe(failed, specialist));
        Assert.Contains("MCP probe failed", failed.Detail, StringComparison.Ordinal);
        Assert.Contains("live verification failed for the head commit", Assert.Single(specialist.Results(RequestApproval)), StringComparison.Ordinal);
        Assert.Equal(1, live.Calls);
        Assert.Empty((await EngineerRunsKit.Inbox(runtime).Read()).Pending);
    }

    // The run waits on work for a live environment once the seats ended: the flow says so with a repeated step, the waits-th time.
    private static async Task<FlowView> LiveWait(INeuronRuntime runtime, IFlows flows, string flowId, EngineerSpecialistScript specialist, int waits = 1)
    {
        await FlowTypeFacts.Eventually(() => flows.Read(flowId, Ct), _ => LiveWaitSteps(runtime, flowId).GetAwaiter().GetResult() >= waits);
        var view = await flows.Read(flowId, Ct);
        Assert.True(view is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.Work }, EngineerRunsKit.Describe(view!, specialist));
        return view!;
    }

    private static async Task<int> LiveWaitSteps(INeuronRuntime runtime, string flowId)
        => (await runtime.Signals<FlowStep>(FlowTypeFacts.Id(flowId), Ct))
            .Count(static step => step is { Step: EngineerFlow.Work, Outcome: StepOutcome.Repeated } && (step.Detail ?? "").StartsWith("live-verify waits:", StringComparison.Ordinal) && (step.Detail ?? "").Contains("nothing was skipped", StringComparison.Ordinal));

    // The index shows the wait before the flow's turn has finished its own calls; the clock jumps past the TestOS call timeout, so
    // let that turn end first or its in-flight call times out and fails the run.
    private static async Task Recheck(INeuronRuntime runtime)
    {
        await runtime.Idle();
        await runtime.Elapse(EngineerFlow.LiveEnvironmentRecheck + TimeSpan.FromMinutes(1), Ct);
    }

    // The workbench view's note, as the model read it.
    private static string Note(string result)
        => System.Text.Json.JsonDocument.Parse(result).RootElement.TryGetProperty("note", out var note) ? note.GetString() ?? string.Empty : result;
}
