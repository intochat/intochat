using System.Diagnostics;
using DigitalBrain.Flows;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Support.Fakes.AI;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Flows;

// The deterministic local self-review gates approval: a head commit with a blocking finding is never offered to a person. The
// specialist repairs it with a new commit, which clears every earlier result, so build, live and self-review run again for it.
public sealed class EngineerFlowSelfReviewFacts : IDisposable
{
    private const string Path = "code/Worker.cs";

    private const string Clean = """
        namespace Demo;

        public static class Worker
        {
            public static int Execute(int x) => x + 1;
        }
        """;

    private const string Swallows = """
        using System;

        namespace Demo;

        public static class Worker
        {
            public static int Execute(int x)
            {
                try { return x + 1; }
                catch (Exception) { }
                return x;
            }
        }
        """;

    private const string Repaired = """
        using System;

        namespace Demo;

        public static class Worker
        {
            public static int Execute(int x) => checked(x + 1);
        }
        """;

    private static string LeaksSecret(int attempt) => $$"""
        namespace Demo;

        public static class Worker
        {
            // Attempt {{attempt}}
            public const string Token = "{{string.Concat("ghp", "_", new string('b', 36))}}";
            public static int Execute(int x) => x + 1;
        }
        """;

    private static readonly string SelfReview = EngineerSpecialistScript.Workbench + "self_review";
    private static readonly string RequestApproval = EngineerSpecialistScript.Workbench + "request_approval";
    private static readonly string Commit = EngineerSpecialistScript.Workbench + "commit";

    private readonly EngineerRunsKit _kit = new("eng-selfreview");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _kit.Dispose();

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_clean_diff_passes_self_review_and_reaches_approval(NeuronRuntimeKind kind)
    {
        var live = new CountingLiveVerifier();
        var specialist = new EngineerSpecialistScript("engsr01").Implements(0, Path, Clean, "Added Execute.").Done();
        await using var fixture = Fixture(kind, "clean", specialist, live);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var run = await Begin(runtime, specialist);

        var waiting = await EngineerRunsKit.Settled(run.Flows, run.FlowId);
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(waiting, specialist));
        specialist.Script.ShouldBeFinished();
        Assert.Equal(1, live.CallCount);

        var summary = await run.Runs.InspectEngineerRun(run.FlowId, Ct);
        Assert.False(summary.SelfReview!.HasBlocking);
        Assert.True(summary.Receipt!.SelfReviewPassed);
        Assert.True(summary.Receipt.LiveVerified);
        Assert.Contains(summary.DiagnosticsAndTraces, line => line.Contains("self-review · passed", StringComparison.Ordinal));

        await run.Flows.Cancel(run.FlowId, "test cleanup", Ct);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_swallowed_exception_refuses_approval_until_a_fix_commit_passes_every_gate_again(NeuronRuntimeKind kind)
    {
        var live = new CountingLiveVerifier();
        var build = new CountingBuildVerifier();
        var specialist = new EngineerSpecialistScript("engsr02")
            .WriteFile(0, Path, Swallows).Commit(0, "Added Execute.").Build(0).VerifyLive(0).SelfReview(0)
            .RequestApproval(0)
            .WriteFile(0, Path, Repaired).Commit(0, "Execute no longer swallows.")
            // The fix commit cleared the old commit's results: approval is refused until they ran for the new head.
            .RequestApproval(0)
            .Build(0).VerifyLive(0).SelfReview(0).RequestApproval(0)
            .Done();
        await using var fixture = Fixture(kind, "repair", specialist, live, build);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var run = await Begin(runtime, specialist);

        var waiting = await EngineerRunsKit.Settled(run.Flows, run.FlowId);
        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, EngineerRunsKit.Describe(waiting, specialist));
        specialist.Script.ShouldBeFinished();

        Assert.Contains("HR-Swallow", specialist.Results(SelfReview)[0], StringComparison.Ordinal);
        var approvals = specialist.Results(RequestApproval);
        Assert.Equal(3, approvals.Count);
        Assert.Contains("self-review found 1 blocking finding", approvals[0], StringComparison.Ordinal);
        Assert.Contains("build-and-test has not run for the head commit", approvals[1], StringComparison.Ordinal);
        Assert.Equal(2, build.Calls);
        Assert.Equal(2, live.CallCount);

        var summary = await run.Runs.InspectEngineerRun(run.FlowId, Ct);
        Assert.False(summary.SelfReview!.HasBlocking);
        Assert.True(summary.Receipt!.LiveVerified);
        Assert.Equal(1, Assert.Single(summary.Instances).SelfReviewRepairAttempts);
        var head = Assert.Single((await EngineerRunsKit.Run(run.Runtime, run.FlowId)).Instances);
        Assert.Contains("checked(x + 1)", head.Commit!.HostRenderedDiff, StringComparison.Ordinal);
        Assert.EndsWith(":" + head.Commit.Commit.Value, waiting.ConfirmationPlanId, StringComparison.Ordinal);

        await run.Flows.Cancel(run.FlowId, "test cleanup", Ct);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task A_repaired_commit_whose_live_check_fails_is_not_offered_for_approval(NeuronRuntimeKind kind)
    {
        var live = new CountingLiveVerifier(failAfterFirstCall: true);
        var specialist = new EngineerSpecialistScript("engsr04")
            .WriteFile(0, Path, Swallows).Commit(0, "Added Execute.").Build(0).VerifyLive(0).SelfReview(0)
            .WriteFile(0, Path, Repaired).Commit(0, "Execute no longer swallows.").Build(0).VerifyLive(0).SelfReview(0)
            .RequestApproval(0)
            .Done();
        await using var fixture = Fixture(kind, "repair-live-fail", specialist, live);
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var run = await Begin(runtime, specialist);

        var failed = await EngineerRunsKit.Settled(run.Flows, run.FlowId);
        Assert.True(failed.Status == FlowStatus.Failed, EngineerRunsKit.Describe(failed, specialist));
        specialist.Script.ShouldBeFinished();
        Assert.Equal(2, live.CallCount);
        Assert.Contains("live verification failed for the head commit", Assert.Single(specialist.Results(RequestApproval)), StringComparison.Ordinal);
        Assert.Contains("Post-repair live verify failed", failed.Detail, StringComparison.Ordinal);
        Assert.Empty((await EngineerRunsKit.Inbox(run.Runtime).Read()).Pending);
    }

    [Theory]
    [InlineData(NeuronRuntimeKind.TestOS)]
    [InlineData(NeuronRuntimeKind.Silo)]
    public async Task An_unfixed_secret_is_never_offered_and_the_repair_budget_ends_the_commits(NeuronRuntimeKind kind)
    {
        var specialist = new EngineerSpecialistScript("engsr03");
        for (var attempt = 1; attempt <= 1 + EngineerFlow.MaxSelfReviewRepairRounds; attempt++)
        {
            specialist.WriteFile(0, Path, LeaksSecret(attempt)).Commit(0, $"Attempt {attempt}.").SelfReview(0);
        }

        specialist.WriteFile(0, Path, LeaksSecret(99)).Commit(0, "One more.").RequestApproval(0).Done("The token is still there.");
        await using var fixture = Fixture(kind, "fail-closed", specialist, new CountingLiveVerifier());
        await using var runtime = await fixture.Start(kind, Ct);
        using var person = runtime.As(Who.Person);
        var run = await Begin(runtime, specialist);

        var failed = await EngineerRunsKit.Settled(run.Flows, run.FlowId);
        Assert.True(failed.Status == FlowStatus.Failed, EngineerRunsKit.Describe(failed, specialist));
        specialist.Script.ShouldBeFinished();
        Assert.Contains("LocalSelfReview blocked", failed.Detail, StringComparison.Ordinal);
        Assert.Contains(LocalSelfReview.SecretRuleId, failed.Detail, StringComparison.Ordinal);

        // Every review found the secret; after the budget the commit itself is refused and approval was never asked for.
        Assert.All(specialist.Results(SelfReview), result => Assert.Contains(LocalSelfReview.SecretRuleId, result, StringComparison.Ordinal));
        Assert.Contains("self-review repair budget is spent", specialist.Results(Commit)[^1], StringComparison.Ordinal);
        Assert.Contains("blocking finding", Assert.Single(specialist.Results(RequestApproval)), StringComparison.Ordinal);
        Assert.Empty((await EngineerRunsKit.Inbox(run.Runtime).Read()).Pending);
        var state = await EngineerRunsKit.Run(run.Runtime, run.FlowId);
        Assert.Null(state.Approval);
        Assert.Equal(1 + EngineerFlow.MaxSelfReviewRepairRounds, Assert.Single(state.Instances).SelfReviewRepairAttempts);
    }

    private EngineerRunsKit.Fixture Fixture(NeuronRuntimeKind kind, string name, EngineerSpecialistScript specialist, ILiveVerifier live, IWorkspaceSandbox? build = null)
        => new(CreateWorkTree(name + "-" + kind), build ?? new CountingBuildVerifier(), live, specialist, new WorkerPlanner());

    private static async Task<StartedRun> Begin(INeuronRuntime runtime, EngineerSpecialistScript specialist)
    {
        var runs = runtime.Get<IEngineerRuns>(IEngineerRuns.Key(runtime.Brain.Value));
        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(RepoSlug: "os", Goal: "Add Execute helper", RunId: specialist.RunKey), Ct);
        Assert.True(started.Ok, started.SummaryText);
        return new StartedRun(runtime, runs, runtime.Get<IFlows>(IFlows.Key(runtime.Brain.Value)), started.FlowId);
    }

    private sealed record StartedRun(INeuronRuntime Runtime, IEngineerRuns Runs, IFlows Flows, string FlowId);

    // A repository whose only file is code/Worker.cs.
    private WorkTreeService CreateWorkTree(string name)
    {
        var root = System.IO.Path.Combine(_kit.Root, name);
        var bareOrigin = System.IO.Path.Combine(root, "origin.git");
        var checkout = System.IO.Path.Combine(root, "source-repo");
        var home = System.IO.Path.Combine(root, "home");
        Directory.CreateDirectory(bareOrigin);
        Directory.CreateDirectory(System.IO.Path.Combine(checkout, "code"));
        Directory.CreateDirectory(home);
        EngineerRunsKit.Git(bareOrigin, "init", "--bare", "--initial-branch=main");
        EngineerRunsKit.Git(checkout, "init", "--initial-branch=main");
        EngineerRunsKit.Git(checkout, "config", "user.name", "Repo Owner");
        EngineerRunsKit.Git(checkout, "config", "user.email", "owner@example.test");
        File.WriteAllText(System.IO.Path.Combine(checkout, "code", "Worker.cs"), """
            namespace Demo;

            public static class Worker
            {
                public static int Execute(int x) => x;
            }
            """);
        EngineerRunsKit.Git(checkout, "add", ".");
        EngineerRunsKit.Git(checkout, "commit", "-m", "Initial commit");
        EngineerRunsKit.Git(checkout, "remote", "add", "origin", bareOrigin);
        EngineerRunsKit.Git(checkout, "push", "-u", "origin", "main");
        var workTree = new WorkTreeService(options: new WorkTreeOptions { HomeDirectory = home, VerifyFormatting = false });
        workTree.RegisterRepository(new RegisteredRepository("os", checkout, DefaultBaseBranch: "main"));
        return workTree;
    }

    // One slice that owns code/Worker.cs: the specialist's writes are confined to it.
    private sealed class WorkerPlanner : IEngineerPlanner
    {
        public Task<EngineerTaskPlan> PlanAsync(string repositoryId, string goal, IReadOnlyList<string> allowedExtensions, int maxChangedFiles, CancellationToken ct = default)
            => Task.FromResult(new EngineerTaskPlan(goal, "Update Worker.cs cleanly.", "Approved.", [],
                [new("t1", "Update Worker", "csharp", [Path], [], "Add Execute method to Worker.")]));
    }

    private sealed class CountingBuildVerifier : IWorkspaceSandbox
    {
        private int _calls;

        public WorkspaceSandboxKind Kind => WorkspaceSandboxKind.LocalSlot;

        public int Calls => Volatile.Read(ref _calls);

        public Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult<EngineerBuildReport?>(new EngineerBuildReport(true, true, true, true, 2, 0, 0, 0, [], 5, "Build & tests passed."));
        }
    }

    private sealed class CountingLiveVerifier(bool failAfterFirstCall = false) : ILiveVerifier
    {
        private int _calls;

        public int CallCount => Volatile.Read(ref _calls);

        public Task<EngineerLiveReport> VerifyLiveAsync(string worktreePath, string goal, IReadOnlyList<string> changedFiles, CancellationToken ct = default)
        {
            var call = Interlocked.Increment(ref _calls);
            return Task.FromResult(failAfterFirstCall && call > 1
                ? new EngineerLiveReport(false, true, false, false, 0, 1, 1, 0, [], [], $"Post-repair live verify failed on check #{call}.")
                : new EngineerLiveReport(true, true, true, true, 0, 0, 0, 0, [], [], $"Live verify green on check #{call}."));
        }
    }
}
