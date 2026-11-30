using DigitalBrain;
using DigitalBrain.Flows;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Support.Fakes.AI;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Flows;

// The verification policy of flow.engineer as a run shows it: every gate runs unless a person switched one off at the start; the
// specialist's call to a switched-off gate answers who switched it off and runs nothing; the run names the skip wherever its status
// is shown; a skip never weakens the person's approval of the exact commit; and nobody but a person or the kernel switches a gate off.
public sealed class EngineerRunVerificationFacts : IDisposable
{
    private static readonly EngineerVerificationPolicy NoGates = new(BuildAndTest: false, LiveVerify: false);

    private static readonly string Build = EngineerSpecialistScript.Workbench + "build";
    private static readonly string VerifyLive = EngineerSpecialistScript.Workbench + "verify_live";
    private static readonly string RequestApproval = EngineerSpecialistScript.Workbench + "request_approval";

    private readonly EngineerRunsKit _kit = new("eng-verify");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _kit.Dispose();

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_run_passes_every_gate_unless_told_otherwise(NeuronRuntimeKind kind)
    {
        var (_, _, workTree) = _kit.CreateRepository("full-" + kind);
        var build = new EngineerRunsKit.CountingBuildVerifier();
        var live = new EngineerRunsKit.ScriptedLiveVerifier();
        var specialist = EngineerRunsKit.ImplementsMultiply("full01");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, live, specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "full01"), Ct);
        Assert.True(started.Ok, started.SummaryText);
        var waiting = await AtApprovalGate(flows, started.FlowId, specialist);

        Assert.Equal(1, build.Calls);
        Assert.Equal(1, live.Calls);
        Assert.DoesNotContain(specialist.Script.Calls, static call => call.ResultText.Contains("switched off", StringComparison.Ordinal));
        var summary = await runs.InspectEngineerRun(started.FlowId, Ct);
        Assert.Equal(EngineerVerificationPolicy.Full, summary.Verification);
        Assert.Empty(summary.Verification!.SkippedGates);
        Assert.DoesNotContain("SKIPPED", summary.SummaryText, StringComparison.Ordinal);
        Assert.DoesNotContain("SKIPPED", (await EngineerRunsKit.Plan(runtime, waiting.ConfirmationPlanId!)).Body, StringComparison.Ordinal);
        await flows.Cancel(started.FlowId, "test cleanup", Ct);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_person_switches_the_gates_off_and_the_run_says_so_everywhere(NeuronRuntimeKind kind)
    {
        var (bareOrigin, _, workTree) = _kit.CreateRepository("skip-" + kind);
        var build = new EngineerRunsKit.CountingBuildVerifier();
        var live = new EngineerRunsKit.ScriptedLiveVerifier();
        var specialist = EngineerRunsKit.ImplementsMultiply("skip01");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, live, specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(
            new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "skip01", Verification: NoGates with { SkippedBy = "someone-else" }),
            Ct);
        Assert.True(started.Ok, started.SummaryText);
        var waiting = await AtApprovalGate(flows, started.FlowId, specialist);

        // Neither gate ran: the specialist's calls answered who switched them off, and approval was not refused for them.
        Assert.Equal(0, build.Calls);
        Assert.Equal(0, live.Calls);
        Assert.Contains("build-and-test was switched off by person; it does not run", Assert.Single(specialist.Results(Build)), StringComparison.Ordinal);
        Assert.Contains("live-verify was switched off by person; it does not run", Assert.Single(specialist.Results(VerifyLive)), StringComparison.Ordinal);
        Assert.DoesNotContain("isError", Assert.Single(specialist.Results(RequestApproval)), StringComparison.Ordinal);

        // The run keeps the policy and who switched the gates off: the caller, not the name the payload gave.
        var run = await EngineerRunsKit.Run(runtime, started.FlowId);
        Assert.Equal(new EngineerVerificationPolicy(false, false, "person"), run.Verification);
        Assert.Null(run.SelectedInstance!.Build);
        Assert.Null(run.SelectedInstance.Live);

        // The summary, Ino's card and the approval a person reads all name the skip.
        const string line = "Verification SKIPPED for build-and-test and live-verify by person";
        var summary = await runs.InspectEngineerRun(started.FlowId, Ct);
        Assert.Equal(run.Verification, summary.Verification);
        Assert.Contains(line, summary.SummaryText, StringComparison.Ordinal);
        Assert.Contains(line, summary.Card!.Summary, StringComparison.Ordinal);
        Assert.Contains(summary.DiagnosticsAndTraces, trace => trace.Contains(line, StringComparison.Ordinal));
        Assert.StartsWith(line, (await EngineerRunsKit.Plan(runtime, waiting.ConfirmationPlanId!)).Body, StringComparison.Ordinal);

        // The skip never weakens the approval: the run waits for a person to approve the exact commit, and only it is pushed.
        var sha = run.SelectedInstance.Commit!.Commit.Value;
        Assert.EndsWith(":" + sha, waiting.ConfirmationPlanId, StringComparison.Ordinal);
        Assert.Null(run.Publication?.PushedRef);
        await runtime.ApproveAsPerson(waiting.ConfirmationPlanId!, Ct);
        var completed = await EngineerRunsKit.Ended(flows, started.FlowId);
        Assert.True(completed.Status == FlowStatus.Completed, completed.Detail);
        Assert.Equal(EngineerFlow.Names, completed.Done);

        var after = await EngineerRunsKit.Run(runtime, started.FlowId);
        Assert.Equal("person", after.Approval?.ApprovedBy);
        Assert.Equal(sha, EngineerRunsKit.Git(bareOrigin, "rev-parse", after.Publication!.PushedRef!).Trim());
        Assert.Contains(line, (await runs.InspectEngineerRun(started.FlowId, Ct)).SummaryText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task One_gate_can_be_switched_off_and_the_other_still_runs(NeuronRuntimeKind kind)
    {
        var (_, _, workTree) = _kit.CreateRepository("partial-" + kind);
        var build = new EngineerRunsKit.CountingBuildVerifier();
        var live = new EngineerRunsKit.ScriptedLiveVerifier();
        var specialist = EngineerRunsKit.ImplementsMultiply("partial01");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, live, specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(
            new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "partial01", Verification: new EngineerVerificationPolicy(BuildAndTest: false)),
            Ct);
        Assert.True(started.Ok, started.SummaryText);
        await AtApprovalGate(flows, started.FlowId, specialist);

        Assert.Equal(0, build.Calls);
        Assert.Equal(1, live.Calls);
        Assert.Contains("switched off by person", Assert.Single(specialist.Results(Build)), StringComparison.Ordinal);
        Assert.DoesNotContain("switched off", Assert.Single(specialist.Results(VerifyLive)), StringComparison.Ordinal);
        var run = await EngineerRunsKit.Run(runtime, started.FlowId);
        Assert.Null(run.SelectedInstance!.Build);
        Assert.True(run.SelectedInstance.Live?.Succeeded);
        Assert.Equal(["build-and-test"], run.Verification.SkippedGates);
        await flows.Cancel(started.FlowId, "test cleanup", Ct);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS, Who.Agent)]
    [InlineData(NeuronRuntimeKind.TestOS, Who.App)]
    [InlineData(NeuronRuntimeKind.Silo, Who.Agent)]
    [InlineData(NeuronRuntimeKind.Silo, Who.App)]
    public async Task Only_a_person_switches_a_gate_off(NeuronRuntimeKind kind, Who who)
    {
        var (_, _, workTree) = _kit.CreateRepository($"refuse-{kind}-{who}");
        var build = new EngineerRunsKit.CountingBuildVerifier();
        // Only the allowed run seats @engineer; the refused ones never start.
        var specialist = EngineerRunsKit.ImplementsMultiply("allowed01");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, new EngineerRunsKit.ScriptedLiveVerifier(), specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));
        var flowId = new NeuronId(runtime.Brain, IEngineerRuns.EngineerFlow, "refuse01").ToString();

        using (runtime.As(who, conversation: who == Who.Agent ? "ino/conversations/main" : null))
        {
            // Through the door: the run is not started and the answer says why.
            var refused = await runs.StartEngineerRun(
                new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "refuse01", Verification: new EngineerVerificationPolicy(LiveVerify: false)),
                Ct);
            Assert.False(refused.Ok);
            Assert.Contains("only a person or the kernel switches a verification gate off", refused.SummaryText, StringComparison.Ordinal);

            // Straight through the flows index with a hand-written payload: refused the same way.
            var payload = """{"runId":"refuse02","repository":"os","goal":"Add Multiply","verification":{"buildAndTest":false,"skippedBy":"person"}}""";
            var error = await Assert.ThrowsAnyAsync<Exception>(() => flows.Start(IEngineerRuns.EngineerFlow, "Skip", null, payload, Ct, flowId: "refuse02"));
            Assert.Contains("only a person or the kernel switches a verification gate off", error.ToString(), StringComparison.Ordinal);
        }

        using var person = runtime.As(Who.Person);
        Assert.Equal(FlowStatus.Pending, (await runtime.Get<IFlowStarter>(FlowTypeFacts.Id(flowId)).Head()).Status);
        Assert.Equal(0, build.Calls);
        Assert.Empty(specialist.Script.Calls);

        // The same caller starts the same run with every gate on.
        EngineerRunSummary allowed;
        using (runtime.As(who, conversation: who == Who.Agent ? "ino/conversations/main" : null))
        {
            allowed = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "allowed01"), Ct);
        }

        Assert.True(allowed.Ok, allowed.SummaryText);
        await AtApprovalGate(flows, allowed.FlowId, specialist);
        Assert.Equal(1, build.Calls);
        Assert.Equal(EngineerVerificationPolicy.Full, (await EngineerRunsKit.Run(runtime, allowed.FlowId)).Verification);
        await flows.Cancel(allowed.FlowId, "test cleanup", Ct);
    }

    private static async Task<FlowView> AtApprovalGate(IFlows flows, string flowId, EngineerSpecialistScript specialist)
    {
        var view = await EngineerRunsKit.Settled(flows, flowId);
        Assert.True(view is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(view, specialist));
        specialist.Script.ShouldBeFinished();
        return view;
    }
}
