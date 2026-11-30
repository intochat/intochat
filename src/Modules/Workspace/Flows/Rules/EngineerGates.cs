using DigitalBrain.Access;
using DigitalBrain.Rules;

namespace IntoChat.OS.Modules.Apps.Flows.Rules;

// The gates of an engineering run, each a rule on the run's own state. The Engineer specialist calls the workbench in any order;
// a call whose gate is broken is refused with the rule's message, so no gate can be skipped. A new commit clears a candidate's
// build, live and self-review results, so every result a gate reads belongs to the candidate's current head commit.

// Only the run's own seated conversations (one per candidate) call the workbench, and a call on one candidate only from that
// candidate's seat; another conversation, an app or a foreign brain never does. A person or the kernel calling directly (the shell, a test) acts for the run's owner and is let through.
internal sealed record RunOwnConversationCalls(Caller? Caller, IReadOnlyCollection<string> Seats) : Rule("apps.engineer-run-own-conversation-calls")
{
    public override bool Broken => Caller switch
    {
        null => true,
        { Actor: Actor.Kernel } => false,
        { Actor: Actor.Person, Conversation: null } => false,
        { Conversation: { } conversation } => !Seats.Contains(conversation, StringComparer.Ordinal),
        _ => true,
    };

    public override string Message => "only this run's own Engineer conversation calls its workbench";
}

// A run that requires ratification edits, commits and builds nothing until a person ratified its plan.
internal sealed record PlanRatified(EngineerRun Run) : Rule("apps.engineer-plan-ratified")
{
    public override bool Broken => Run.Plan is null || (Run.RequirePlanRatification && Run.RatifiedPlan is not { Ratified: true });
    public override string Message => Run.Plan is null
        ? "draft the plan first (DraftPlan)"
        : "a person has not ratified the plan yet; wait for the ratification";
}

// The candidate exists and has its worktree.
internal sealed record CandidateHasWorktree(EngineerRun Run, int Candidate) : Rule("apps.engineer-candidate-has-worktree")
{
    public override bool Broken => Candidate < 0 || Candidate >= Run.Instances.Length || Run.Instances[Candidate].Lease is null;
    public override string Message => $"candidate {Candidate} has no worktree on this run ({Run.Instances.Length} candidate(s))";
}

// The candidate has a head commit to check.
internal sealed record CandidateCommitted(EngineerInstance Instance) : Rule("apps.engineer-candidate-committed")
{
    public override bool Broken => Instance.Commit is null;
    public override string Message => $"candidate {Instance.InstanceIndex} has no commit yet; commit its edits first (Commit)";
}

// Build-and-test passed for the head commit, unless a person switched the gate off when starting the run.
internal sealed record BuildPassedForHead(EngineerRun Run, EngineerInstance Instance) : Rule("apps.engineer-build-passed-for-head")
{
    public override bool Broken => !Run.BuildGatePassed(Instance);
    public override string Message => Instance.Build is { } build
        ? $"build-and-test failed for the head commit: {build.Summary}"
        : "build-and-test has not run for the head commit (Build)";
}

// Live verification passed for the head commit, unless a person switched it off or the installation has no live environment
// (recorded as not available, which the approver reads first).
internal sealed record LiveVerifiedForHead(EngineerRun Run, EngineerInstance Instance) : Rule("apps.engineer-live-verified-for-head")
{
    public override bool Broken => !Run.LiveGatePassed(Instance);
    public override string Message => Instance.Live is { } live
        ? $"live verification failed for the head commit: {live.Summary}"
        : "live verification has not run for the head commit (VerifyLive)";
}

// The deterministic self-review of the head diff ran and found nothing blocking.
internal sealed record SelfReviewClean(EngineerInstance Instance) : Rule("apps.engineer-self-review-clean")
{
    public override bool Broken => Instance.SelfReview is not { HasBlocking: false };
    public override string Message => Instance.SelfReview is { } report
        ? $"self-review found {report.BlockingCount} blocking finding(s); fix them and commit again"
        : "self-review has not run for the head commit (SelfReview)";
}

// Publishing needs a person's approval of a confirmation bound to the commit being published.
internal sealed record ApprovedForHeadSha(string? PlanId, bool Approved, string? HeadSha) : Rule("apps.engineer-approved-for-head-sha")
{
    public override bool Broken => !Approved
        || string.IsNullOrWhiteSpace(PlanId)
        || string.IsNullOrWhiteSpace(HeadSha)
        || !PlanId.EndsWith(":" + HeadSha, StringComparison.Ordinal);

    public override string Message => Approved
        ? $"the approval '{PlanId}' is not bound to the head commit '{HeadSha}'"
        : "a person has not approved publishing this commit";
}

// Nothing more is done on a run that has ended.
internal sealed record RunNotOver(bool Over) : Rule("apps.engineer-run-not-over")
{
    public override bool Broken => Over;
    public override string Message => "this engineering run has ended";
}

// Every edit, the specialist's own or an external harness's, passes the same gates before it is committed: no Roslyn error in a
// changed C# file and a healthy UI state graph for every changed screen.
internal sealed record EditPassesGates(string? Refusal) : Rule("apps.engineer-edit-passes-gates")
{
    public override bool Broken => Refusal is not null;
    public override string Message => $"the edit does not pass the gates: {Refusal}";
}

// The change card must be able to show the committed diff to the person who approves it.
internal sealed record ChangeCardAccepts(string? Refusal) : Rule("apps.engineer-change-card-accepts")
{
    public override bool Broken => Refusal is not null;
    public override string Message => $"the change card refuses the diff: {Refusal}";
}

// A candidate's repairs are bounded: after Max failed builds no more builds run, and after Max blocked self-reviews no more commits.
internal sealed record WithinRepairBudget(string What, int Used, int Max) : Rule("apps.engineer-within-repair-budget")
{
    public override bool Broken => Used >= Max;
    public override string Message => $"the {What} repair budget is spent ({Used} of {Max}); this candidate stays as it is";
}

// A worktree read or edit stays inside the candidate worktree, its change policy, its changed-file budget and its slice's owned
// paths, and names a path that is there.
internal sealed record EditStaysConfined(string? Refusal) : Rule("apps.engineer-edit-stays-confined")
{
    public override bool Broken => Refusal is not null;
    public override string Message => $"the worktree refuses this: {Refusal}";
}
