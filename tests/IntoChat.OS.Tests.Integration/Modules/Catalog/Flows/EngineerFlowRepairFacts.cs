using System.Text.Json;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Support.Fakes.AI;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Flows;

// A red build is repaired by the Engineer specialist itself: it reads the failure, commits a fix and builds again. The run bounds
// the repairs (EngineerFlow.MaxBuildRepairRounds) and never offers a red head commit for approval.
public sealed class EngineerFlowRepairFacts : IDisposable
{
    private const string Path = "code/Calculator.cs";

    private readonly EngineerRunsKit _kit = new("eng-repair");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _kit.Dispose();

    private static string Divide(string body, int attempt = 0) => $$"""
        namespace Demo;

        public static class Calculator
        {
            public static int Add(int a, int b) => a + b;
            // Attempt {{attempt}}
            public static int Divide(int a, int b) => {{body}};
        }
        """;

    private static readonly string Buggy = Divide("a - b");

    private static readonly string Fixed = Divide("b == 0 ? throw new System.DivideByZeroException() : a / b");

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_failing_build_is_fixed_by_a_new_commit_and_the_passing_head_reaches_approval(NeuronRuntimeKind kind)
    {
        var (_, _, workTree) = _kit.CreateRepository("repair-" + kind);
        var build = new ContentInspectingBuildVerifier();
        var specialist = new EngineerSpecialistScript("engrepair01")
            .WriteFile(0, Path, Buggy).Commit(0, "Added Divide.").Build(0)
            // Out of order: approval while the head commit's build is red is refused, and changes nothing.
            .RequestApproval(0)
            .ReplaceInFile(0, Path, "a - b", "b == 0 ? throw new System.DivideByZeroException() : a / b").Commit(0, "Divide throws on zero.")
            .Build(0).VerifyLive(0).SelfReview(0).RequestApproval(0)
            .Done("Added Divide.");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, new EngineerRunsKit.ScriptedLiveVerifier(), specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Divide method to Calculator", RunId: "engrepair01"), Ct);
        Assert.True(started.Ok, started.SummaryText);
        var waiting = await EngineerRunsKit.Settled(flows, started.FlowId);
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(waiting, specialist));
        specialist.Script.ShouldBeFinished();

        // The first build failed on the buggy commit; the model read the failing test and the gate that refused its approval.
        var builds = specialist.Results(EngineerSpecialistScript.Workbench + "build");
        Assert.Equal(2, builds.Count);
        Assert.Contains("Divide_ByZero_Throws", builds[0], StringComparison.Ordinal);
        var approvals = specialist.Results(EngineerSpecialistScript.Workbench + "request_approval");
        Assert.Contains("build-and-test failed for the head commit", approvals[0], StringComparison.Ordinal);
        Assert.Equal(2, build.VerificationCount);

        // The head commit offered to the person is the fixed one, built green, after exactly one failed build.
        var run = await EngineerRunsKit.Run(runtime, started.FlowId);
        var winner = Assert.Single(run.Instances);
        Assert.True(winner.Build?.Succeeded);
        Assert.Equal(1, winner.FailedBuilds);
        Assert.Contains("DivideByZeroException", winner.Commit!.HostRenderedDiff, StringComparison.Ordinal);
        Assert.EndsWith(":" + winner.Commit.Commit.Value, waiting.ConfirmationPlanId, StringComparison.Ordinal);

        await flows.Cancel(started.FlowId, "test cleanup", Ct);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task After_the_repair_budget_no_build_runs_and_the_run_ends_without_an_approval(NeuronRuntimeKind kind)
    {
        Assert.Equal(3, EngineerFlow.MaxBuildRepairRounds);

        var (_, _, workTree) = _kit.CreateRepository("exhausted-" + kind);
        var build = new ContentInspectingBuildVerifier();
        var specialist = new EngineerSpecialistScript("engrepair02");
        for (var attempt = 1; attempt <= 1 + EngineerFlow.MaxBuildRepairRounds; attempt++)
        {
            specialist.WriteFile(0, Path, Divide("a - b", attempt)).Commit(0, $"Attempt {attempt}.").Build(0);
        }

        // One more try after the budget is spent: the build is refused before it runs, and approval stays refused.
        specialist.WriteFile(0, Path, Fixed).Commit(0, "Last try.").Build(0).RequestApproval(0).Done("I could not make the tests pass.");
        await using var fixture = new EngineerRunsKit.Fixture(workTree, build, new EngineerRunsKit.ScriptedLiveVerifier(), specialist);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var flows = runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value));

        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Divide method to Calculator", RunId: "engrepair02"), Ct);
        var failed = await EngineerRunsKit.Settled(flows, started.FlowId);
        Assert.True(failed.Status == FlowStatus.Failed, EngineerRunsKit.Describe(failed, specialist));
        specialist.Script.ShouldBeFinished();
        Assert.DoesNotContain(EngineerFlow.ApprovalGate, failed.Done);
        Assert.Contains("check #4", failed.Detail, StringComparison.Ordinal);

        // 1 build plus MaxBuildRepairRounds repairs ran; the fifth was refused by the budget rule and never reached the sandbox.
        Assert.Equal(1 + EngineerFlow.MaxBuildRepairRounds, build.VerificationCount);
        var builds = specialist.Results(EngineerSpecialistScript.Workbench + "build");
        Assert.Equal(2 + EngineerFlow.MaxBuildRepairRounds, builds.Count);
        Assert.Contains("build repair budget is spent", builds[^1], StringComparison.Ordinal);
        Assert.Contains("build-and-test failed for the head commit", Assert.Single(specialist.Results(EngineerSpecialistScript.Workbench + "request_approval")), StringComparison.Ordinal);

        var run = await EngineerRunsKit.Run(runtime, started.FlowId);
        Assert.Equal(1 + EngineerFlow.MaxBuildRepairRounds, Assert.Single(run.Instances).FailedBuilds);
        Assert.Null(run.Approval);
        Assert.Empty((await EngineerRunsKit.Inbox(runtime).Read()).Pending);
    }

    // Green only for the commit that throws on a zero divisor; every other commit fails the Divide_ByZero_Throws test.
    private sealed class ContentInspectingBuildVerifier : IWorkspaceSandbox
    {
        private int _verifications;

        public WorkspaceSandboxKind Kind => WorkspaceSandboxKind.LocalSlot;

        public int VerificationCount => Volatile.Read(ref _verifications);

        public async Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
        {
            var attempt = Interlocked.Increment(ref _verifications);
            var source = await File.ReadAllTextAsync(System.IO.Path.Combine(worktreePath, "code", "Calculator.cs"), ct).ConfigureAwait(false);
            return source.Contains("DivideByZeroException", StringComparison.Ordinal)
                ? new EngineerBuildReport(true, true, true, true, 4, 0, 0, 0, [], 12, $"Build & tests passed on check #{attempt}.")
                : new EngineerBuildReport(false, true, true, false, 3, 1, 0, 1,
                    ["Failed test 'Demo.CalculatorFacts.Divide_ByZero_Throws': Expected DivideByZeroException on check #" + attempt],
                    15, $"Test failure on check #{attempt}: Demo.CalculatorFacts.Divide_ByZero_Throws failed.");
        }
    }
}
