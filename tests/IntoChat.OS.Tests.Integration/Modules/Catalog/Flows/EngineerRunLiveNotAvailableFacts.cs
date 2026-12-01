using System.Collections.Immutable;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Flows;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Support.Fakes.AI;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Flows;

// An installation with no live environment configured cannot live-verify at all. There verify_live records live-verify as not
// available, which is neither a pass nor a person's skip; approval is allowed, and the person reads first that the change was not
// live-verified. The installation decides this, never the caller.
public sealed class EngineerRunLiveNotAvailableFacts : IDisposable
{
    private const string Line = "NOT LIVE-VERIFIED: no live environment is available on this installation";

    private static readonly string VerifyLive = EngineerSpecialistScript.Workbench + "verify_live";
    private static readonly string RequestApproval = EngineerSpecialistScript.Workbench + "request_approval";

    private readonly EngineerRunsKit _kit = new("eng-nolive");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _kit.Dispose();

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task With_no_live_environment_configured_the_run_records_not_available_and_a_person_approves_knowingly(NeuronRuntimeKind kind)
    {
        var (bareOrigin, _, workTree) = _kit.CreateRepository("na-" + kind);
        var build = new EngineerRunsKit.CountingBuildVerifier();
        var specialist = EngineerRunsKit.ImplementsMultiply("na01");
        // The product's own verifier, as the catalog registers it: no candidate verifier, no live endpoint.
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, liveVerifier: null, specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "na01"), Ct);
        Assert.True(started.Ok, started.SummaryText);
        var waiting = await EngineerRunsKit.Settled(flows, started.FlowId);
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(waiting, specialist));
        specialist.Script.ShouldBeFinished();

        // Build-and-test ran and gated. verify_live ran nothing and answered why; the run says so in its steps.
        Assert.Equal(1, build.Calls);
        Assert.Contains(EngineerFlow.LiveVerifyNotAvailableReason, Assert.Single(specialist.Results(VerifyLive)), StringComparison.Ordinal);
        Assert.Contains("NOT live-verified", EngineerFlow.LiveVerifyNotAvailableReason, StringComparison.Ordinal);
        Assert.Contains(await runtime.Signals<FlowStep>(FlowTypeFacts.Id(started.FlowId), Ct), static step => step.Detail == EngineerFlow.LiveVerifyNotAvailableReason);

        // Not a pass (no live report) and not a person's skip (the gate is on, nobody skipped).
        var run = await EngineerRunsKit.Run(runtime, started.FlowId);
        Assert.Equal(new EngineerVerificationPolicy(BuildAndTest: true, LiveVerify: true, SkippedBy: null, LiveVerifyNotAvailable: true), run.Verification);
        Assert.False(run.Verification.SkipsAny);
        Assert.True(run.SelectedInstance!.Build?.Succeeded);
        Assert.Null(run.SelectedInstance.Live);

        // Said wherever the run is shown, and first on the approval the person reads.
        var summary = await runs.InspectEngineerRun(started.FlowId, Ct);
        Assert.Equal(run.Verification, summary.Verification);
        Assert.Contains(Line, summary.SummaryText, StringComparison.Ordinal);
        Assert.Contains(Line, summary.Card!.Summary, StringComparison.Ordinal);
        Assert.Contains(summary.DiagnosticsAndTraces, trace => trace.Contains(Line, StringComparison.Ordinal));
        Assert.DoesNotContain("SKIPPED", summary.SummaryText, StringComparison.Ordinal);
        Assert.StartsWith(Line, (await EngineerRunsKit.Plan(runtime, waiting.ConfirmationPlanId!)).Body, StringComparison.Ordinal);

        // A person still approves the exact commit, and it is pushed.
        await runtime.ApproveAsPerson(waiting.ConfirmationPlanId!, Ct);
        var completed = await EngineerRunsKit.Ended(flows, started.FlowId);
        Assert.True(completed.Status == FlowStatus.Completed, EngineerRunsKit.Describe(completed, specialist));
        Assert.Equal(EngineerFlow.Names, completed.Done);
        var after = await EngineerRunsKit.Run(runtime, started.FlowId);
        Assert.Equal(after.SelectedInstance!.Commit!.Commit.Value, EngineerRunsKit.Git(bareOrigin, "rev-parse", after.Publication!.PushedRef!).Trim());
        Assert.True(after.Verification.LiveVerifyNotAvailable);
        Assert.Contains(Line, (await runs.InspectEngineerRun(started.FlowId, Ct)).SummaryText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task Build_and_test_still_gates_a_run_that_cannot_be_live_verified(NeuronRuntimeKind kind)
    {
        var (_, _, workTree) = _kit.CreateRepository("nabuild-" + kind);
        var specialist = EngineerRunsKit.ImplementsMultiply("na02");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, new FailingBuildVerifier(), liveVerifier: null, specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "na02"), Ct);
        var ended = await EngineerRunsKit.Settled(flows, started.FlowId);

        Assert.True(ended.Status == FlowStatus.Failed, EngineerRunsKit.Describe(ended, specialist));
        Assert.Contains("Build failed.", ended.Detail, StringComparison.Ordinal);
        Assert.Contains("build-and-test failed for the head commit", Assert.Single(specialist.Results(RequestApproval)), StringComparison.Ordinal);
        Assert.DoesNotContain(EngineerFlow.ApprovalGate, ended.Done);
        Assert.Empty((await EngineerRunsKit.Inbox(runtime).Read()).Pending);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS, Who.Person)]
    [InlineData(NeuronRuntimeKind.TestOS, Who.Agent)]
    [InlineData(NeuronRuntimeKind.TestOS, Who.App)]
    [InlineData(NeuronRuntimeKind.Silo, Who.Person)]
    [InlineData(NeuronRuntimeKind.Silo, Who.Agent)]
    [InlineData(NeuronRuntimeKind.Silo, Who.App)]
    public async Task No_caller_produces_not_available_by_argument(NeuronRuntimeKind kind, Who who)
    {
        var (_, _, workTree) = _kit.CreateRepository($"arg-{kind}-{who}");
        // An environment is configured and answers: live-verify must run whatever the caller writes.
        var live = new EngineerRunsKit.EnvironmentLiveVerifier();
        var specialist = EngineerRunsKit.ThenImplementsMultiply(EngineerRunsKit.ImplementsMultiply("arg01"), "arg02");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, new EngineerRunsKit.CountingBuildVerifier(), live, specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));
        var conversation = who == Who.Agent ? "ino/conversations/main" : null;

        // Through the door, with the outcome written into the request.
        EngineerRunSummary viaDoor;
        using (runtime.As(who, conversation: conversation))
        {
            viaDoor = await runs.StartEngineerRun(
                new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "arg01", Verification: new EngineerVerificationPolicy(LiveVerifyNotAvailable: true)),
                Ct);
        }

        Assert.True(viaDoor.Ok, viaDoor.SummaryText);
        using (runtime.As(Who.Person))
        {
            await AtApprovalGateWithLiveRun(runtime, flows, viaDoor.FlowId, specialist);
        }

        // Straight through the flows index with a hand-written payload; the seats of the two runs take their turns one after another.
        string viaIndex;
        using (runtime.As(who, conversation: conversation))
        {
            const string payload = """{"runId":"arg02","repository":"os","goal":"Add Multiply to Calculator","verification":{"buildAndTest":true,"liveVerify":true,"liveVerifyNotAvailable":true}}""";
            viaIndex = await flows.Start(IEngineerRuns.EngineerFlow, "Forged", null, payload, Ct, flowId: "arg02");
        }

        using (runtime.As(Who.Person))
        {
            await AtApprovalGateWithLiveRun(runtime, flows, viaIndex, specialist);
        }

        specialist.Script.ShouldBeFinished();
        Assert.Equal(2, live.Calls);
    }

    // A brain holds a run that the nine-stage pipeline parked at live-verify, because the verifier answered that it had nothing to
    // check against. The brain runs this version, where the installation is known to have no live environment: the stored steps are
    // mapped onto work, the run seats @engineer on its own worktree and commit, and live-verify is recorded as not available.
    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_run_parked_at_the_old_live_verify_step_moves_on_after_the_step_mapping(NeuronRuntimeKind kind)
    {
        const string runKey = "parked01";
        var (_, _, workTree) = _kit.CreateRepository("parked-" + kind);
        var build = new EngineerRunsKit.CountingBuildVerifier();
        var live = new EngineerRunsKit.EnvironmentLiveVerifier { Configured = false };
        var specialist = new EngineerSpecialistScript(runKey).VerifyLive(0).SelfReview(0).RequestApproval(0).Done("The parked change is ready.");
        // The earlier version recorded no person to act for; the brain's verified owner is the run's owner, so the seat acts for them.
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, live, specialist, identity: new EngineerRunsKit.BrainOwnerIdentity("facts", "person"));
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var flowId = new NeuronId(runtime.Brain, IEngineerRuns.EngineerFlow, runKey);

        // What the earlier version stored: the plan, the worktree and its commit, a passing build, and a wait at live-verify.
        var parked = await ParkedAtLiveVerify(workTree, flowId, runKey);
        await runtime.SeedState(flowId, JsonSerializer.Serialize(parked, RuntimeProtocol.OptionsFor(typeof(FlowState<EngineerRun>))), Ct);

        // The flows index never saw this run start; its own head tells where it stands. Reading it activates the run.
        var starter = runtime.Get<IFlowStarter>(flowId);
        var head = await starter.Head();
        for (var i = 0; i < 400 && !(head.Status is FlowStatus.Failed or FlowStatus.Completed
            || (head.Status == FlowStatus.Waiting
                && head.Done.Contains(EngineerFlow.Work)
                && (await EngineerRunsKit.Inbox(runtime).Read()).Pending.Count() == 1)); i++)
        {
            await Task.Delay(50, Ct);
            head = await starter.Head();
        }

        var steps = string.Join(Environment.NewLine, (await runtime.Signals<FlowStep>(flowId, Ct)).Select(static step => $"{step.Step} {step.Outcome}: {step.Detail}"));
        Assert.True(head is { Status: FlowStatus.Waiting, Done: [EngineerFlow.Work] }, $"{head.Status} done [{string.Join(", ", head.Done)}]: {steps}" + Environment.NewLine
            + string.Join(Environment.NewLine, specialist.Script.Calls.Select(static call => $"{call.Name} -> {call.ResultText}")));
        specialist.Script.ShouldBeFinished();

        // The stored work is kept: the same commit, built once by the earlier version, is offered without building again.
        var run = await EngineerRunsKit.Run(runtime, flowId.ToString());
        Assert.Equal(parked.Inner.SelectedInstance!.Commit!.Commit.Value, run.SelectedInstance!.Commit!.Commit.Value);
        Assert.Equal(0, build.Calls);
        Assert.Equal(0, live.Calls);
        Assert.True(run.Verification.LiveVerifyNotAvailable);
        Assert.Null(run.Verification.SkippedBy);
        Assert.Null(run.SelectedInstance.Live);
        Assert.Contains(await runtime.Signals<FlowStep>(flowId, Ct), static step => step.Detail == EngineerStepMapping.Note);
        var pending = Assert.Single((await EngineerRunsKit.Inbox(runtime).Read()).Pending);
        Assert.EndsWith(":" + run.SelectedInstance.Commit.Commit.Value, pending.PlanId, StringComparison.Ordinal);
        Assert.StartsWith(Line, pending.Plan.Body, StringComparison.Ordinal);
    }

    // The same stored run in a brain whose verified owner is somebody else: nobody is acted for, so no seat takes a turn and the run
    // fails closed without touching the worktree's commit or asking anyone to approve.
    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_stored_run_whose_owner_is_not_the_brains_verified_owner_fails_closed(NeuronRuntimeKind kind)
    {
        const string runKey = "parked03";
        var (_, _, workTree) = _kit.CreateRepository("mismatch-" + kind);
        var specialist = new EngineerSpecialistScript(runKey).VerifyLive(0).RequestApproval(0).Done();
        await using var fixture = new EngineerRunsKit.Fixture(workTree, new EngineerRunsKit.CountingBuildVerifier(), new EngineerRunsKit.EnvironmentLiveVerifier { Configured = false },
            specialist, identity: new EngineerRunsKit.BrainOwnerIdentity("facts", "someone-else"));
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var flowId = new NeuronId(runtime.Brain, IEngineerRuns.EngineerFlow, runKey);
        var parked = await ParkedAtLiveVerify(workTree, flowId, runKey);
        await runtime.SeedState(flowId, JsonSerializer.Serialize(parked, RuntimeProtocol.OptionsFor(typeof(FlowState<EngineerRun>))), Ct);

        var starter = runtime.Get<IFlowStarter>(flowId);
        var head = await starter.Head();
        for (var i = 0; i < 400 && head.Status is not (FlowStatus.Failed or FlowStatus.Completed); i++)
        {
            await Task.Delay(50, Ct);
            head = await starter.Head();
        }

        Assert.Equal(FlowStatus.Failed, head.Status);
        Assert.Contains(await runtime.Signals<FlowStep>(flowId, Ct), static step => (step.Detail ?? "").Contains("has no person to act for", StringComparison.Ordinal));
        Assert.Empty(specialist.Script.Calls);
        Assert.Empty((await EngineerRunsKit.Inbox(runtime).Read()).Pending);
        Assert.Null((await EngineerRunsKit.Run(runtime, flowId.ToString())).Approval);
    }

    // The same wait on this version: a configured environment answered that it had nothing to check against, so the run waits on
    // work. The installation then has no live environment, and at its next recheck the seat records live-verify as not available.
    [Fact]
    public async Task A_run_waiting_for_a_live_environment_moves_on_at_its_next_recheck_when_there_is_none()
    {
        var (_, _, workTree) = _kit.CreateRepository("parked-recheck");
        var live = new EngineerRunsKit.EnvironmentLiveVerifier { Configured = true, Answer = EngineerRunsKit.NoEnvironment };
        var specialist = new EngineerSpecialistScript("parked02")
            .WriteFile(0, "code/Calculator.cs", EngineerRunsKit.Multiply(0)).Commit(0, "Added Multiply.").Build(0).VerifyLive(0).SelfReview(0)
            .RequestApproval(0).Done("Nothing to live-verify against yet.")
            .VerifyLive(0).RequestApproval(0).Done("Live verification is not available here.");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, new EngineerRunsKit.CountingBuildVerifier(), live, specialist);
        await using var runtime = await fixture.Start(NeuronRuntimeKind.TestOS, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "parked02"), Ct);
        await EngineerRunsKit.LiveWait(runtime, flows, started.FlowId, specialist);
        live.Configured = false;

        await EngineerRunsKit.Recheck(runtime);
        var atGate = await EngineerRunsKit.Settled(flows, started.FlowId);
        Assert.True(atGate is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(atGate, specialist));
        specialist.Script.ShouldBeFinished();
        Assert.Equal(1, live.Calls);
        var run = await EngineerRunsKit.Run(runtime, started.FlowId);
        Assert.True(run.Verification.LiveVerifyNotAvailable);
        Assert.StartsWith(Line, (await EngineerRunsKit.Plan(runtime, atGate.ConfirmationPlanId!)).Body, StringComparison.Ordinal);

        await flows.Cancel(started.FlowId, "test cleanup", Ct);
    }

    // An environment that is configured but cannot be reached is not "not available": the run waits, as before.
    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_configured_environment_that_cannot_be_reached_still_makes_the_run_wait(NeuronRuntimeKind kind)
    {
        var (_, _, workTree) = _kit.CreateRepository("unreach-" + kind);
        var live = new EngineerRunsKit.EnvironmentLiveVerifier { Configured = true, Answer = EngineerRunsKit.NoEnvironment };
        var specialist = EngineerRunsKit.ImplementsMultiply("unreach01");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, new EngineerRunsKit.CountingBuildVerifier(), live, specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Multiply to Calculator", RunId: "unreach01"), Ct);
        var waiting = await EngineerRunsKit.LiveWait(runtime, flows, started.FlowId, specialist);

        Assert.DoesNotContain(EngineerFlow.Work, waiting.Done);
        Assert.Equal(1, live.Calls);
        Assert.DoesNotContain(EngineerFlow.LiveVerifyNotAvailableReason, Assert.Single(specialist.Results(VerifyLive)), StringComparison.Ordinal);
        Assert.Contains("live verification has not run for the head commit", Assert.Single(specialist.Results(RequestApproval)), StringComparison.Ordinal);
        Assert.False((await EngineerRunsKit.Run(runtime, started.FlowId)).Verification.LiveVerifyNotAvailable);
        Assert.Empty((await EngineerRunsKit.Inbox(runtime).Read()).Pending);

        await flows.Cancel(started.FlowId, "test cleanup", Ct);
    }

    private static async Task AtApprovalGateWithLiveRun(INeuronRuntime runtime, IFlows flows, string flowId, EngineerSpecialistScript specialist)
    {
        var view = await EngineerRunsKit.Settled(flows, flowId);
        Assert.True(view is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(view, specialist));
        var run = await EngineerRunsKit.Run(runtime, flowId);
        Assert.Equal(EngineerVerificationPolicy.Full, run.Verification);
        Assert.True(run.SelectedInstance!.Live?.Succeeded);
        Assert.DoesNotContain(await runtime.Signals<FlowStep>(FlowTypeFacts.Id(flowId), Ct), static step => step.Detail == EngineerFlow.LiveVerifyNotAvailableReason);
        await flows.Cancel(flowId, "test cleanup", Ct);
    }

    // A run as the nine-stage pipeline stored it while it waited at live-verify, with its own worktree and commit.
    private static async Task<FlowState<EngineerRun>> ParkedAtLiveVerify(IWorkTree workTree, NeuronId flowId, string runKey)
    {
        const string goal = "Add Multiply to Calculator";
        var lease = await workTree.PrepareAsync(RepositoryId.Parse("os"), runKey, goal, ct: Ct);
        await File.WriteAllTextAsync(Path.Combine(lease.TreePath, "code", "Calculator.cs"), EngineerRunsKit.Multiply(0), Ct);
        var commit = await workTree.VerifyAndCommitAsync(lease, "Add Multiply to Calculator", Ct);
        var plan = new EngineerTaskPlan(goal, "Update Calculator.cs.", "Approved.", [],
            [new("t1", "Implement Multiply", "csharp", ["code/Calculator.cs"], [], "Add Multiply(int a, int b) to Calculator.")]);
        var inner = EngineerRun.Start(runKey, RepositoryId.Parse("os"), goal)
            .WithPlan(plan)
            .WithLeases(runKey, [lease])
            .WithUpdatedInstances(
            [
                new EngineerInstance(0, lease, ["t1"], new CoderEdit("Added Multiply.", "scripted-model", [RepoPath.Parse("code/Calculator.cs")]), [], commit,
                    new EngineerBuildReport(true, true, true, true, 4, 0, 0, 0, [], 10, "Build & tests passed."), Status: "built"),
            ], 0);
        var started = DateTimeOffset.UtcNow.AddMinutes(-40);
        return new FlowState<EngineerRun>(
            flowId.ToString(), goal, "person", Guid.NewGuid().ToString("N"), FlowStatus.Waiting,
            ["brainstorm-and-plan", "prepare-worktree", "implement-tasks", "build-and-test"],
            Current: "live-verify",
            Waiting: new Waiting("live-verify", WaitReason.Schedule, started.AddMinutes(70), null),
            Relations: ImmutableList<FlowRelation>.Empty, ParentFlowId: null, Started: started, Ended: null, Inner: inner);
    }

    private sealed class FailingBuildVerifier : IWorkspaceSandbox
    {
        public WorkspaceSandboxKind Kind => WorkspaceSandboxKind.LocalSlot;

        public Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
            => Task.FromResult<EngineerBuildReport?>(new EngineerBuildReport(false, false, true, false, 0, 1, 0, 1, ["Calculator.cs(7,1): error CS1002"], 10, "Build failed."));
    }
}
