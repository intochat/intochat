using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Tests.Support;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.Extensions.DependencyInjection;
using static IntoChat.OS.Tests.E2E.EngineerJourneyKit;

namespace IntoChat.OS.Tests.E2E;

/// <summary>
/// Live in-process OS end-to-end tournament journey: an <c>N = 2</c> <see cref="EngineerFlow"/> run seats the scripted
/// <c>@engineer</c> specialist on each candidate worktree, scores both diffs deterministically, lets the person promote w2,
/// re-binds the SHA-bound confirmation to w2's commit at <c>approval-gate</c>, and publishes exactly w2's commit to a bare
/// Git remote.
/// </summary>
public sealed class EngineerTournamentJourneys
{
    private const string RunId = "tournament01";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ParallelTwoCandidateWorktreeTournamentScoresBothDiffsPromotesCandidateW2InEngineerAppAndPublishesW2CommitToOrigin()
    {
        using var tempHome = new TestHome();
        try
        {
            await RunTournamentJourneyAsync(tempHome.Path);
        }
        finally
        {
            ClearReadOnlyAttributes(tempHome.Path);
        }
    }

    private async Task RunTournamentJourneyAsync(string homeRoot)
    {
        var (bareOrigin, sourceRepo, workTreeHome, volumeRoot) = SeedMathKit(homeRoot);
        var configuration = Configuration();
        var workTree = WorkTree(configuration, sourceRepo, bareOrigin, workTreeHome, volumeRoot);

        // w1 is the surgical patch (the smaller diff); w2 is the defensive refactor with an extra helper. w2 first asks for approval
        // of a commit that has not been built, which the build gate refuses.
        var script = new EngineerSpecialistScript(RunId)
            .AddMember(0, CalculatorPath, "Calculator", "Subtract", "public static int Subtract(int a, int b) => a - b;")
            .AddMember(0, CalculatorPath, "Calculator", "Clamp", "public static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);")
            .ShipsForApproval(0, "Surgical patch: Subtract and Clamp.")
            .Done("w1: surgical Subtract and Clamp.")
            .AddMember(1, CalculatorPath, "Calculator", "Subtract", "public static int Subtract(int a, int b) => checked(a - b);")
            .AddMember(1, CalculatorPath, "Calculator", "Clamp", """
                public static int Clamp(int value, int min, int max)
                {
                    if (min > max)
                    {
                        throw new global::System.ArgumentOutOfRangeException(nameof(min), "min cannot exceed max.");
                    }

                    return value < min ? min : (value > max ? max : value);
                }
                """)
            .AddMember(1, CalculatorPath, "Calculator", "ClampNonNegative", "public static int ClampNonNegative(int value, int max) => Clamp(value, 0, max < 0 ? 0 : max);")
            .Commit(1, "Clean refactor: checked Subtract, guarded Clamp and ClampNonNegative.")
            .RequestApproval(1)
            .Build(1).VerifyLive(1).SelfReview(1).RequestApproval(1)
            .Done("w2: checked Subtract, guarded Clamp and ClampNonNegative.");

        var roslyn = new WorktreeRoslynAnalyzer();
        using var liveVerifier = new EngineerLiveVerifier(configuration, sandboxes: new([FakeCandidateSandbox.Healthy()]));
        await using var services = Services(script, new ModelCalls(), s =>
        {
            s.AddSingleton(configuration);
            s.AddSingleton<IWorkTree>(workTree);
            s.AddSingleton<IEngineerPlanner>(new TournamentPlanner());
            s.AddSingleton<IWorkspaceSandbox>(sp => new EngineerBuildVerifier(configuration, sp.GetRequiredService<IConfinedProcessRunner>()));
            s.AddSingleton<ILiveVerifier>(liveVerifier);
            s.AddSingleton<IWorktreeRoslyn>(roslyn);
        });

        await using var os = TestOS.Local(o => o.Services = services);
        var brain = new BrainId($"tournament-{Guid.NewGuid():N}");
        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        os.RegisterEngineering(typeof(CreatorApp));

        // 1. Launch an N = 2 candidate tournament on ContainerVolume worktrees via IEngineerRuns.
        var runs = os.Get<IEngineerRuns>(IEngineerRuns.Key(brain.Value));
        var started = await runs.StartEngineerRun(new EngineerDelegationRequest(
            RepoSlug: "os",
            Goal: "Add Subtract and bounded Clamp helpers to Calculator",
            ParallelInstances: 2,
            Backend: "ContainerVolume",
            RunId: RunId), Ct);
        Assert.True(started.Ok, started.SummaryText);
        var flowId = started.FlowId;

        // 2. Both seats end with their candidate ready; the best-ranked one waits at approval-gate.
        var waiting = await UntilApprovalGate(os, runs, flowId, Ct);
        Assert.True(
            waiting.Status == FlowStatus.Waiting && waiting.CurrentStage == "approval-gate",
            $"Expected tournament flow.engineer run to park at approval-gate, got {waiting.Status} ({waiting.CurrentStage}): {waiting.SummaryText}");
        script.Script.ShouldBeFinished();
        Assert.Equal(2, waiting.ParallelInstances);
        Assert.NotNull(waiting.Candidates);
        Assert.Equal(2, waiting.Candidates!.Length);

        // w2's approval before its build was refused by the build gate; its later request, after every gate passed, was accepted.
        var approvals = script.Results(EngineerSpecialistScript.Workbench + "request_approval");
        Assert.Equal(3, approvals.Count);
        Assert.DoesNotContain("apps.engineer-", approvals[0], StringComparison.Ordinal);
        AssertRefused(approvals[1], "apps.engineer-build-passed-for-head");
        Assert.DoesNotContain("apps.engineer-", approvals[2], StringComparison.Ordinal);

        var candidateW1 = waiting.Candidates.Single(static c => c.InstanceIndex == 0);
        var candidateW2 = waiting.Candidates.Single(static c => c.InstanceIndex == 1);
        Assert.EndsWith("-w1", candidateW1.BranchName, StringComparison.Ordinal);
        Assert.EndsWith("-w2", candidateW2.BranchName, StringComparison.Ordinal);
        Assert.True(candidateW1.Score.AllGatesPassed, candidateW1.Score.Summary);
        Assert.True(candidateW2.Score.AllGatesPassed, candidateW2.Score.Summary);

        var shaW1 = candidateW1.Score.CommitSha!;
        var shaW2 = candidateW2.Score.CommitSha!;
        Assert.Equal(40, shaW1.Length);
        Assert.Equal(40, shaW2.Length);
        Assert.NotEqual(shaW1, shaW2);
        Assert.NotEqual(candidateW1.Score.UnifiedDiff, candidateW2.Score.UnifiedDiff);
        Assert.DoesNotContain("ClampNonNegative", candidateW1.Score.UnifiedDiff, StringComparison.Ordinal);
        Assert.Contains("ClampNonNegative", candidateW2.Score.UnifiedDiff, StringComparison.Ordinal);

        // Candidate w1 has the smaller surgical diff -> higher deterministic score -> selected by default (#0).
        Assert.True(candidateW1.Score.ChangedLines < candidateW2.Score.ChangedLines);
        Assert.True(candidateW1.Score.TotalScore > candidateW2.Score.TotalScore);
        Assert.Equal(1, candidateW1.Rank);
        Assert.Equal(2, candidateW2.Rank);
        Assert.Equal(0, waiting.SelectedCandidateIndex);
        Assert.Equal(shaW1, waiting.WinningCommitSha);

        var initialPlanId = waiting.ConfirmationPlanId!;
        Assert.Equal($"app:engineer:{RunId}:{shaW1}", initialPlanId);
        Assert.Equal(string.Empty, RunGit(bareOrigin, ["branch", "--list", "ino/*"]).Trim());

        // 3. The person promotes candidate w2; the SHA-locked confirmation re-binds from shaW1 to shaW2 and the old one is withdrawn.
        var afterPromotion = await runs.SelectEngineerCandidate(flowId, 1, Ct);
        await os.Idle();
        afterPromotion = await runs.InspectEngineerRun(flowId, Ct);
        Assert.Equal(1, afterPromotion.SelectedCandidateIndex);
        Assert.Equal(shaW2, afterPromotion.WinningCommitSha);
        Assert.Equal("approval-gate", afterPromotion.CurrentStage);
        var promotedPlanId = afterPromotion.ConfirmationPlanId!;
        Assert.Equal($"app:engineer:{RunId}:{shaW2}", promotedPlanId);

        var inbox = os.Get<IConfirmationInbox>(new NeuronId(brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey));
        var pendingAfterSwitch = (await inbox.Read()).Pending;
        Assert.DoesNotContain(pendingAfterSwitch, p => p.PlanId == initialPlanId);
        var pendingW2 = Assert.Single(pendingAfterSwitch, p => p.PlanId == promotedPlanId);
        Assert.Equal(EngineerFlow.ConfirmationKind, pendingW2.Plan.Kind);
        Assert.Equal(shaW2, pendingW2.Plan.Subject);

        // 4. Approve the re-bound confirmation as the owner; only w2's branch and commit reach origin and both worktrees are cleaned.
        await inbox.Resolve(promotedPlanId, approve: true);
        var completed = await UntilEnded(os, runs, flowId, Ct);
        Assert.True(
            completed.Status == FlowStatus.Completed,
            $"Expected flow.engineer to complete after owner approval of promoted w2 plan, got {completed.Status}: {completed.SummaryText}");
        Assert.Equal(EngineerFlow.Names, completed.CompletedStages);
        Assert.Equal(1, completed.SelectedCandidateIndex);
        Assert.Equal(shaW2, completed.WinningCommitSha);
        Assert.Equal($"refs/heads/{candidateW2.BranchName}", completed.PushedRef);

        var remoteBranches = RunGit(bareOrigin, ["branch", "--list", "ino/*"]).Trim();
        Assert.Contains(candidateW2.BranchName, remoteBranches, StringComparison.Ordinal);
        Assert.DoesNotContain(candidateW1.BranchName, remoteBranches, StringComparison.Ordinal);

        var remoteCommitSha = RunGit(bareOrigin, ["rev-parse", completed.PushedRef!]).Trim();
        Assert.Equal(shaW2, remoteCommitSha);
        var remoteCalculatorSource = RunGit(bareOrigin, ["show", $"{remoteCommitSha}:{CalculatorPath}"]);
        Assert.Contains("public static int Subtract(int a, int b) => checked(a - b);", remoteCalculatorSource, StringComparison.Ordinal);
        Assert.Contains("public static int ClampNonNegative(int value, int max)", remoteCalculatorSource, StringComparison.Ordinal);

        foreach (var inst in await Instances(os, flowId))
        {
            var treePath = inst.GetProperty("lease").GetProperty("treePath").GetString()!;
            Assert.False(Directory.Exists(treePath), $"Worktree '{treePath}' must be cleaned up after tournament publication.");
        }

        Assert.NotNull(completed.Receipt);
        Assert.Equal(shaW2, completed.Receipt!.CommitSha);
        Assert.Empty((await inbox.Read()).Pending);
    }

    // The run drafts its plan here: one slice owning Calculator.cs for every candidate.
    private sealed class TournamentPlanner : IEngineerPlanner
    {
        public Task<EngineerTaskPlan> PlanAsync(
            string repositoryId,
            string goal,
            IReadOnlyList<string> allowedExtensions,
            int maxChangedFiles,
            CancellationToken ct = default)
            => Task.FromResult(new EngineerTaskPlan(
                Goal: goal,
                ArchitectureSummary: "Candidate strategies on MathKit.Calculator across isolated ContainerVolume worktrees.",
                CriticReview: "Score candidates deterministically on Release build, zero warnings, zero telemetry errors, and diff cleanliness.",
                Transcript: [new("User", "user", "Goal & Scope", goal)],
                Tasks: [new("t1-calculator", "Add Subtract and bounded Clamp", "csharp", [CalculatorPath], [], "Add Subtract and Clamp")]));
    }
}
