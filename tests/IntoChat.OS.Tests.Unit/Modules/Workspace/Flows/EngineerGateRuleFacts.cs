using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Flows.Rules;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Tests;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// Every gate of an engineering run is a rule on the run's own state: each fact breaks one rule and then meets it, so no gate can
// pass on a state it was not written for.
public sealed class EngineerGateRuleFacts
{
    private const string RunKey = "gate01";

    private static readonly BrainId Brain = new("owner");

    private static readonly Actor.Person Owner = new("person", "person");

    private static EdgeAuthority Edge => TestEdge.Authority;

    private static readonly string[] Seats =
    [
        EngineerSpecialist.SeatConversation(Brain, RunKey, 0),
        EngineerSpecialist.SeatConversation(Brain, RunKey, 1),
    ];

    private static readonly CommitSha Head = CommitSha.Parse(new string('d', 40));

    private static readonly CommitSha Other = CommitSha.Parse(new string('e', 40));

    private static readonly WorkTreeLease Lease = new(
        RunKey, "os", "/repo", "/wt/0", "/repo/.git/wt/0", new string('c', 64), "main", new string('0', 40), "ino/feat-gate01",
        "intochat/os", "https://github.com/intochat/os.git");

    private static readonly EngineerBuildReport BuildGreen = new(true, true, true, true, 4, 0, 0, 0, [], 10, "Build & tests passed.");
    private static readonly EngineerBuildReport BuildRed = new(false, true, false, false, 4, 1, 0, 0, ["CalculatorFacts.Multiplies"], 10, "1 test failed.");
    private static readonly EngineerLiveReport LiveGreen = new(true, true, true, true, 0, 0, 0, 0, [], [], "Live verify green.");
    private static readonly EngineerLiveReport LiveRed = new(false, true, false, true, 0, 0, 1, 0, [], ["error span"], "An error span on the trace.");

    private static readonly SelfReviewReport ReviewClean = SelfReviewReport.Empty;
    private static readonly SelfReviewReport ReviewBlocked = new(
        [new ReviewFinding("swallowed-exception", ReviewFindingSource.Analyzer, "code/Calculator.cs", 7, ReviewSeverity.Blocking, "catch swallows the exception")]);

    private static EngineerRun Run(EngineerVerificationPolicy? verification = null, bool requireRatification = false, int candidates = 1)
        => EngineerRun.Start(RunKey, RepositoryId.Parse("os"), "Add Multiply to Calculator", instanceCount: candidates,
            requirePlanRatification: requireRatification, verification: verification);

    private static EngineerInstance Committed(EngineerBuildReport? build = null, EngineerLiveReport? live = null, SelfReviewReport? review = null)
        => new(0, Lease, [], Commit: ChangeSet.FromDiff(Head, [RepoPath.Parse("code/Calculator.cs")], "--- a/code/Calculator.cs\n+++ b/code/Calculator.cs\n@@ -1 +1 @@\n-a\n+b\n"),
            Build: build, Live: live, SelfReview: review);

    private static EngineerTaskPlan Plan()
        => new("Add Multiply to Calculator", "Update Calculator.cs.", "", [], [], Slices: [Slice("s1", "code/Calculator.cs")]);

    private static EngineerTaskSlice Slice(string id, params string[] owned) => new(id, id, owned, []);

    private static RatifiedPlan Ratification(bool ratified)
        => new("Add Multiply to Calculator", "Update Calculator.cs.", [], [Slice("s1", "code/Calculator.cs")], ratified, ratified ? "person" : null);

    public static TheoryData<string, bool> CallersOfTheWorkbench => new()
    {
        { "seat w1 of this run", false },
        { "seat w2 of this run", false },
        { "a person directly", false },
        { "the kernel", false },
        { "a seat of another run", true },
        { "Ino's own conversation", true },
        { "a person typing in a conversation", true },
        { "an app", true },
        { "the scheduler", true },
        { "a conversation of another brain", true },
        { "nobody", true },
    };

    private static Caller? CallerNamed(string name) => name switch
    {
        "seat w1 of this run" => Edge.Agent(Owner, Brain, Seats[0]),
        "seat w2 of this run" => Edge.Agent(Owner, Brain, Seats[1]),
        "a person directly" => Edge.Person("person", "person", Brain),
        "the kernel" => Edge.Kernel(Brain),
        "a seat of another run" => Edge.Agent(Owner, Brain, EngineerSpecialist.SeatConversation(Brain, "other01", 0)),
        "Ino's own conversation" => Edge.Agent(Owner, Brain, "owner/ino/conversations/main"),
        "a person typing in a conversation" => Edge.Person("person", "person", Brain, "owner/ino/conversations/main"),
        "an app" => Edge.App("tasks", Owner, Brain),
        "the scheduler" => Edge.Scheduler(Brain),
        "a conversation of another brain" => Edge.Agent(Owner, new BrainId("stranger"), EngineerSpecialist.SeatConversation(new BrainId("stranger"), RunKey, 0)),
        "nobody" => null,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(CallersOfTheWorkbench))]
    public void OnlyTheRunsOwnSeatsAPersonDirectlyOrTheKernelCallTheWorkbench(string caller, bool refused)
    {
        var rule = new RunOwnConversationCalls(CallerNamed(caller), Seats);

        Assert.Equal(refused, rule.Broken);
        Assert.Equal("apps.engineer-run-own-conversation-calls", rule.Name);
    }

    [Fact]
    public void SeatsAreOneConversationPerCandidateUnderTheRunKey()
    {
        Assert.Equal("owner/flow-conv/gate01/w1", EngineerSpecialist.SeatConversation(Brain, RunKey, 0));
        Assert.Equal("owner/flow-conv/gate01/w2", EngineerSpecialist.SeatConversation(Brain, RunKey, 1));
        Assert.Equal("flow-conv/gate01/w3", EngineerSpecialist.SeatKey(RunKey, 2));
    }

    [Fact]
    public void NothingIsEditedBeforeAPlanAndBeforeAPersonRatifiedItWhenTheRunRequiresIt()
    {
        var noPlan = new PlanRatified(Run());
        Assert.True(noPlan.Broken);
        Assert.Contains("DraftPlan", noPlan.Message, StringComparison.Ordinal);

        Assert.False(new PlanRatified(Run().WithPlan(Plan())).Broken);

        var waiting = new PlanRatified(Run(requireRatification: true).WithPlan(Plan()).WithDraftPlan(Ratification(ratified: false)));
        Assert.True(waiting.Broken);
        Assert.Contains("ratified", waiting.Message, StringComparison.Ordinal);

        Assert.False(new PlanRatified(Run(requireRatification: true).WithPlan(Plan()).WithRatifiedPlan(Ratification(ratified: true))).Broken);
        Assert.Equal("apps.engineer-plan-ratified", noPlan.Name);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void ACandidateOutsideTheRunHasNoWorktree(int candidate)
    {
        var run = Run(candidates: 2).WithPlan(Plan()).WithLeases(RunKey, [Lease, Lease with { TreePath = "/wt/1" }]);

        var rule = new CandidateHasWorktree(run, candidate);

        Assert.True(rule.Broken);
        Assert.Contains($"candidate {candidate}", rule.Message, StringComparison.Ordinal);
        Assert.False(new CandidateHasWorktree(run, 1).Broken);
        Assert.Equal("apps.engineer-candidate-has-worktree", rule.Name);
    }

    [Fact]
    public void ACandidateWhoseWorktreeIsNotPreparedYetHasNoWorktree()
    {
        var run = Run().WithUpdatedInstances([new EngineerInstance(0, Lease: null, [])]);

        Assert.True(new CandidateHasWorktree(run, 0).Broken);
    }

    [Fact]
    public void GatesThatReadAHeadCommitRefuseACandidateWithoutOne()
    {
        var rule = new CandidateCommitted(new EngineerInstance(0, Lease, []));

        Assert.True(rule.Broken);
        Assert.Contains("Commit", rule.Message, StringComparison.Ordinal);
        Assert.False(new CandidateCommitted(Committed()).Broken);
        Assert.Equal("apps.engineer-candidate-committed", rule.Name);
    }

    [Fact]
    public void BuildMustPassForTheHeadCommitUnlessAPersonSwitchedItOff()
    {
        var run = Run();

        var notRun = new BuildPassedForHead(run, Committed());
        Assert.True(notRun.Broken);
        Assert.Contains("has not run", notRun.Message, StringComparison.Ordinal);

        var red = new BuildPassedForHead(run, Committed(build: BuildRed));
        Assert.True(red.Broken);
        Assert.Contains("1 test failed.", red.Message, StringComparison.Ordinal);

        Assert.False(new BuildPassedForHead(run, Committed(build: BuildGreen)).Broken);

        var off = Run(new EngineerVerificationPolicy(BuildAndTest: false)).WithVerificationSkippedBy("person");
        Assert.False(new BuildPassedForHead(off, Committed()).Broken);
        // A build that ran and failed is never forgiven, even with the gate switched off.
        Assert.True(new BuildPassedForHead(off, Committed(build: BuildRed)).Broken);
        Assert.Equal("apps.engineer-build-passed-for-head", red.Name);
    }

    [Fact]
    public void LiveVerificationMustPassForTheHeadCommitUnlessSwitchedOffOrNotAvailable()
    {
        var run = Run();

        var notRun = new LiveVerifiedForHead(run, Committed());
        Assert.True(notRun.Broken);
        Assert.Contains("has not run", notRun.Message, StringComparison.Ordinal);

        var red = new LiveVerifiedForHead(run, Committed(live: LiveRed));
        Assert.True(red.Broken);
        Assert.Contains("An error span on the trace.", red.Message, StringComparison.Ordinal);

        Assert.False(new LiveVerifiedForHead(run, Committed(live: LiveGreen)).Broken);
        Assert.False(new LiveVerifiedForHead(run.WithLiveVerifyNotAvailable(), Committed()).Broken);
        Assert.False(new LiveVerifiedForHead(Run(new EngineerVerificationPolicy(LiveVerify: false)), Committed()).Broken);
        Assert.True(new LiveVerifiedForHead(run.WithLiveVerifyNotAvailable(), Committed(live: LiveRed)).Broken);
        Assert.Equal("apps.engineer-live-verified-for-head", red.Name);
    }

    [Fact]
    public void SelfReviewMustHaveRunAndFoundNothingBlocking()
    {
        var notRun = new SelfReviewClean(Committed());
        Assert.True(notRun.Broken);
        Assert.Contains("has not run", notRun.Message, StringComparison.Ordinal);

        var blocked = new SelfReviewClean(Committed(review: ReviewBlocked));
        Assert.True(blocked.Broken);
        Assert.Contains("1 blocking finding", blocked.Message, StringComparison.Ordinal);

        var warningOnly = new SelfReviewReport([new ReviewFinding("style", ReviewFindingSource.Analyzer, "code/Calculator.cs", 3, ReviewSeverity.Warning, "naming")]);
        Assert.False(new SelfReviewClean(Committed(review: warningOnly)).Broken);
        Assert.False(new SelfReviewClean(Committed(review: ReviewClean)).Broken);
        Assert.Equal("apps.engineer-self-review-clean", blocked.Name);
    }

    [Fact]
    public void PublishingNeedsAnApprovalBoundToTheHeadCommit()
    {
        var planId = "app:engineer:gate01:" + Head.Value;

        Assert.False(new ApprovedForHeadSha(planId, Approved: true, Head.Value).Broken);

        var notApproved = new ApprovedForHeadSha(planId, Approved: false, Head.Value);
        Assert.True(notApproved.Broken);
        Assert.Contains("has not approved", notApproved.Message, StringComparison.Ordinal);

        // An approval of another commit's plan id never publishes this one.
        var otherSha = new ApprovedForHeadSha("app:engineer:gate01:" + Other.Value, Approved: true, Head.Value);
        Assert.True(otherSha.Broken);
        Assert.Contains(Head.Value, otherSha.Message, StringComparison.Ordinal);

        // A plan id that only contains the SHA, not ends with it, is not bound to it.
        Assert.True(new ApprovedForHeadSha(planId + ":r2", Approved: true, Head.Value).Broken);
        Assert.True(new ApprovedForHeadSha(Head.Value, Approved: true, Head.Value).Broken);
        Assert.True(new ApprovedForHeadSha(null, Approved: true, Head.Value).Broken);
        Assert.True(new ApprovedForHeadSha(planId, Approved: true, null).Broken);
        Assert.True(new ApprovedForHeadSha(planId, Approved: true, " ").Broken);
        Assert.Equal("apps.engineer-approved-for-head-sha", otherSha.Name);
    }

    [Fact]
    public void AnEditThatFailsTheEditGatesIsRefused()
    {
        var rule = new EditPassesGates("code/Calculator.cs(7,1): error CS1002: ; expected");

        Assert.True(rule.Broken);
        Assert.Contains("CS1002", rule.Message, StringComparison.Ordinal);
        Assert.False(new EditPassesGates(null).Broken);
        Assert.Equal("apps.engineer-edit-passes-gates", rule.Name);
    }

    [Fact]
    public void ADiffTheChangeCardCannotShowIsRefused()
    {
        var rule = new ChangeCardAccepts("the diff is too large to show");

        Assert.True(rule.Broken);
        Assert.Contains("too large", rule.Message, StringComparison.Ordinal);
        Assert.False(new ChangeCardAccepts(null).Broken);
        Assert.Equal("apps.engineer-change-card-accepts", rule.Name);
    }

    [Fact]
    public void RepairsStopWhenTheBudgetIsSpent()
    {
        var builds = 1 + EngineerFlow.MaxBuildRepairRounds;
        Assert.False(new WithinRepairBudget("build", builds - 1, builds).Broken);

        var spent = new WithinRepairBudget("build", builds, builds);
        Assert.True(spent.Broken);
        Assert.Contains("build repair budget is spent", spent.Message, StringComparison.Ordinal);
        Assert.True(new WithinRepairBudget("self-review", builds + 1, builds).Broken);
        Assert.Equal("apps.engineer-within-repair-budget", spent.Name);
    }

    [Fact]
    public void NothingMoreIsDoneOnARunThatEnded()
    {
        Assert.True(new RunNotOver(Over: true).Broken);
        Assert.False(new RunNotOver(Over: false).Broken);
        Assert.Equal("apps.engineer-run-not-over", new RunNotOver(true).Name);
    }

    [Fact]
    public void ADraftedPlanWithAFileInTwoParallelSlicesIsRefused()
    {
        Assert.True(new NoOverlappingFileSlices([Slice("a", "code/Calculator.cs"), Slice("b", "code/Calculator.cs")]).Broken);
        Assert.False(new NoOverlappingFileSlices([Slice("a", "code/Calculator.cs"), Slice("b", "code/Other.cs")]).Broken);
    }
}
