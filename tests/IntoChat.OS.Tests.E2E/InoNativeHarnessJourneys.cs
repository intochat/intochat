using System.Text;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Memory;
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
/// Live in-process OS end-to-end journeys of an InoNative <see cref="EngineerFlow"/> run on the Engineer specialist:
/// <see cref="IWorkingMemory"/> brief hydration into each <c>@engineer</c> seat, plan ratification
/// (<see cref="IEngineerRuns.RatifyEngineerPlan"/>), <c>CleanupTargets</c> deletion, writes confined to the ratified slices'
/// owned paths, real <c>dotnet build -c Release</c>, <see cref="ISessionJournal"/> writeback, self-repair of Roslyn diagnostics
/// through the specialist's fix commit, and person SHA-bound publication to a bare Git remote.
/// </summary>
public sealed class InoNativeHarnessJourneys
{
    private const string Brief = "Delete LegacyObsoleteMath.cs before adding Subtract on Calculator and Dot on Vector2Int.";
    private const string Dot = "public static int Dot(Vector2Int a, Vector2Int b) => (a.X * b.X) + (a.Y * b.Y);";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task InoNativeMissionHydratesWorkingMemoryDeletesCleanupTargetsConfinesWritesToRatifiedSlicesWritesSessionJournalAndPushesToOrigin()
    {
        using var tempHome = new TestHome();
        try
        {
            await RunInoNativeMissionJourneyAsync(tempHome.Path);
        }
        finally
        {
            ClearReadOnlyAttributes(tempHome.Path);
        }
    }

    [Fact]
    public async Task InoNativeMissionSynthesizesCodeGraphPlanAndSelfRepairsDiagnosticsThroughAFixCommit()
    {
        using var tempHome = new TestHome();
        try
        {
            await RunCodeGraphAndSelfRepairJourneyAsync(tempHome.Path);
        }
        finally
        {
            ClearReadOnlyAttributes(tempHome.Path);
        }
    }

    private async Task RunInoNativeMissionJourneyAsync(string homeRoot)
    {
        var (bareOrigin, sourceRepo, workTreeHome, volumeRoot) = SeedMathKit(homeRoot, withVectorAndLegacy: true);
        var configuration = Configuration();
        var workTree = WorkTree(configuration, sourceRepo, bareOrigin, workTreeHome, volumeRoot);

        // Each seat edits both ratified slices of its own worktree. A write outside every slice's owned paths is refused first.
        const string runId = "inonative2x2";
        var script = new EngineerSpecialistScript(runId);
        foreach (var candidate in new[] { 0, 1 })
        {
            script.Read()
                .WriteFile(candidate, "modules/MathKit/Unowned.cs", "namespace MathKit;\n\npublic static class Unowned;\n")
                .AddMember(candidate, CalculatorPath, "Calculator", "Subtract", candidate == 0
                    ? "public static int Subtract(int a, int b) => a - b;"
                    : "public static int Subtract(int a, int b) => checked(a - b);")
                .AddMember(candidate, VectorPath, "Vector2Int", "Dot", Dot)
                .ShipsForApproval(candidate, $"Completed slice-calc and slice-vec on w{candidate + 1}.")
                .Done($"w{candidate + 1}: Subtract and Dot, LegacyObsoleteMath deleted.");
        }

        var calls = new ModelCalls();
        var roslyn = new WorktreeRoslynAnalyzer();
        using var liveVerifier = new EngineerLiveVerifier(configuration, sandboxes: new([FakeCandidateSandbox.Healthy()]));
        await using var services = Services(script, calls, s =>
        {
            s.AddSingleton(configuration);
            s.AddSingleton<IWorkTree>(workTree);
            s.AddSingleton<IEngineerPlanner>(new DisjointTwoSlicePlanner());
            s.AddSingleton<IWorkspaceSandbox>(sp => new EngineerBuildVerifier(configuration, sp.GetRequiredService<IConfinedProcessRunner>()));
            s.AddSingleton<ILiveVerifier>(liveVerifier);
            s.AddSingleton<IWorktreeRoslyn>(roslyn);
        });

        await using var os = TestOS.Local(o => o.Services = services);
        var brain = new BrainId($"inonative-{Guid.NewGuid():N}");
        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        os.RegisterEngineering(typeof(CreatorApp));

        // 1. Seed IWorkingMemory with SOUL, USER, and a PROJECT brief for 'os'.
        var workingMemory = os.Get<IWorkingMemory>(IWorkingMemory.NeuronIdOf(brain));
        await workingMemory.SetSlice(WorkingMemorySliceKind.Soul, "Ino native parallel engineering engine.");
        await workingMemory.SetSlice(WorkingMemorySliceKind.User, "Owner requires zero warnings and clean trash deletion.");
        await workingMemory.PutBrief("os-mathkit-brief", "os MathKit Project Architecture Brief", "project", Brief);

        // 2. Start a 2-worktree InoNative mission that requires plan ratification.
        var runs = os.Get<IEngineerRuns>(IEngineerRuns.Key(brain.Value));
        var started = await runs.StartEngineerRun(
            new EngineerDelegationRequest(
                RepoSlug: "os",
                Goal: "Delete LegacyObsoleteMath and implement Subtract on Calculator plus Dot on Vector2Int",
                ParallelInstances: 2,
                Backend: "ContainerVolume",
                RunId: runId,
                RequirePlanRatification: true,
                Harness: EngineeringHarnessKind.InoNative,
                CleanupTargets: [LegacyPath]),
            Ct);
        var flowId = started.FlowId;

        var awaitingRatification = await Until(os, runs, flowId, static s => s.AwaitingPlanRatification, Ct);
        Assert.True(awaitingRatification.AwaitingPlanRatification, awaitingRatification.SummaryText);
        Assert.Equal(FlowStatus.Waiting, awaitingRatification.Status);
        Assert.Equal("work", awaitingRatification.CurrentStage);
        Assert.Equal(EngineeringHarnessKind.InoNative, awaitingRatification.Harness);
        Assert.Empty(calls.All);

        // 3. Ratify the plan: two disjoint slices plus the LegacyObsoleteMath.cs cleanup target.
        EngineerTaskSlice[] approvedSlices =
        [
            new(SliceId: "slice-calc", Title: "Add Subtract to Calculator", OwnedPaths: [CalculatorPath], DependsOnSliceIds: [], AssignedAgentKey: "@engineer", Language: "csharp", Instructions: "Add Subtract to Calculator"),
            new(SliceId: "slice-vec", Title: "Add Dot product to Vector2Int", OwnedPaths: [VectorPath], DependsOnSliceIds: [], AssignedAgentKey: "@engineer", Language: "csharp", Instructions: "Add Dot to Vector2Int"),
        ];
        _ = await runs.RatifyEngineerPlan(flowId, approvedCleanupTargets: [LegacyPath], slices: approvedSlices, ct: Ct);

        // 4. The seats work in turn; the best-ranked ready candidate waits at approval-gate.
        var waitingAtGate = await UntilApprovalGate(os, runs, flowId, Ct);
        Assert.True(
            waitingAtGate.Status == FlowStatus.Waiting && waitingAtGate.CurrentStage == "approval-gate",
            $"Expected mission to park at approval-gate, got {waitingAtGate.Status} ({waitingAtGate.CurrentStage}): {waitingAtGate.SummaryText}");
        var unfinished = Record.Exception(script.Script.ShouldBeFinished);
        Assert.True(unfinished is null, $"{unfinished?.Message}\n{waitingAtGate.SummaryText}\n{Transcript(script)}\n=== model calls ===\n{ModelTranscript(calls)}");

        // The working-memory brief was hydrated into every seat's context, and the seat read the ratified slices.
        Assert.NotEmpty(calls.All);
        Assert.All(calls.All, static call => Assert.Contains(
            Brief,
            string.Join("\n", call.Messages.Select(static m => m.Text).Prepend(call.Instructions ?? string.Empty)),
            StringComparison.Ordinal));
        Assert.All(script.Results(EngineerSpecialistScript.Workbench + "read"), static view =>
        {
            Assert.Contains("slice-calc", view, StringComparison.Ordinal);
            Assert.Contains("slice-vec", view, StringComparison.Ordinal);
        });

        // A write outside the ratified slices is refused and never reaches the worktree.
        var unowned = script.Results(EngineerSpecialistScript.Worktree + "write_file");
        Assert.Equal(2, unowned.Count);
        Assert.All(unowned, static r => Assert.Contains("Unowned.cs", r, StringComparison.Ordinal));
        foreach (var inst in await Instances(os, flowId))
        {
            var tree = inst.GetProperty("lease").GetProperty("treePath").GetString()!;
            Assert.False(File.Exists(Path.Combine(tree, "modules", "MathKit", "Unowned.cs")), "A write outside the ratified slices must not reach the worktree.");
        }

        Assert.Equal(2, waitingAtGate.Instances.Length);
        Assert.All(waitingAtGate.Instances, static inst =>
        {
            Assert.True(inst.BuildSucceeded);
            Assert.True(inst.LiveSucceeded);
            Assert.Equal([LegacyPath], inst.DeletedFiles!);
            Assert.Contains(LegacyPath, inst.ChangedFiles);
            Assert.Contains(CalculatorPath, inst.ChangedFiles);
            Assert.Contains(VectorPath, inst.ChangedFiles);
            Assert.DoesNotContain("modules/MathKit/Unowned.cs", inst.ChangedFiles);
        });

        // ISessionJournal recorded the approval-gate milestone with the project brief and the open approval thread.
        var sessionJournal = os.Get<ISessionJournal>(ISessionJournal.NeuronIdOf(brain));
        var journalAtGate = await sessionJournal.ReadReturningView();
        Assert.Equal("os-mathkit-brief", journalAtGate.ActiveProjectBrief);
        Assert.NotEmpty(journalAtGate.Sessions);
        Assert.Contains(journalAtGate.OpenThreads, t => t.Contains(waitingAtGate.ConfirmationPlanId!, StringComparison.Ordinal));

        // 5. Approve the SHA-bound confirmation as the owner: push, cleanup and journal resolution.
        var inbox = os.Get<IConfirmationInbox>(new NeuronId(brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey));
        await inbox.Resolve(waitingAtGate.ConfirmationPlanId!, approve: true);

        var completed = await UntilEnded(os, runs, flowId, Ct);
        Assert.True(completed.Status == FlowStatus.Completed, $"Expected InoNative mission to complete cleanly, got {completed.Status}: {completed.SummaryText}");
        Assert.Equal(EngineerFlow.Names, completed.CompletedStages);
        Assert.NotNull(completed.PushedRef);

        var remoteCommitSha = RunGit(bareOrigin, ["rev-parse", completed.PushedRef!]).Trim();
        Assert.Equal(completed.WinningCommitSha, remoteCommitSha);

        var remoteTreeFiles = RunGit(bareOrigin, ["ls-tree", "-r", "--name-only", remoteCommitSha]);
        Assert.DoesNotContain("LegacyObsoleteMath.cs", remoteTreeFiles, StringComparison.Ordinal);
        Assert.DoesNotContain("Unowned.cs", remoteTreeFiles, StringComparison.Ordinal);
        Assert.Contains(CalculatorPath, remoteTreeFiles, StringComparison.Ordinal);
        Assert.Contains(VectorPath, remoteTreeFiles, StringComparison.Ordinal);
        Assert.Contains("Subtract(", RunGit(bareOrigin, ["show", $"{remoteCommitSha}:{CalculatorPath}"]), StringComparison.Ordinal);
        Assert.Contains("Dot(", RunGit(bareOrigin, ["show", $"{remoteCommitSha}:{VectorPath}"]), StringComparison.Ordinal);

        foreach (var inst in await Instances(os, flowId))
        {
            var tree = inst.GetProperty("lease").GetProperty("treePath").GetString()!;
            Assert.False(Directory.Exists(tree), $"Worktree '{tree}' must be cleaned up after publish.");
        }

        var journalAfter = await sessionJournal.ReadReturningView();
        Assert.DoesNotContain(journalAfter.OpenThreads, t => t.Contains(waitingAtGate.ConfirmationPlanId!, StringComparison.Ordinal));
        Assert.Contains(completed.PushedRef!, journalAfter.FormattedMarkdown, StringComparison.Ordinal);
    }

    private async Task RunCodeGraphAndSelfRepairJourneyAsync(string homeRoot)
    {
        var (bareOrigin, sourceRepo, workTreeHome, volumeRoot) = SeedMathKit(homeRoot, withVectorAndLegacy: true);
        var configuration = Configuration();
        var workTree = WorkTree(configuration, sourceRepo, bareOrigin, workTreeHome, volumeRoot, WorkTreeBackendKind.LocalGit);

        // The seat's first draft of Subtract has a type error (CS0029). The edit gate refuses the commit; the seat reads the
        // diagnostics, repairs the member with an AST edit and commits again, and only that fix commit is built and approved.
        const string runId = "inonativev2run";
        var script = new EngineerSpecialistScript(runId)
            .WriteFile(0, CalculatorPath, """
                namespace MathKit;

                public static class Calculator
                {
                    public static int Add(int a, int b) => a + b;
                    public static int Subtract(int a, int b) => "broken_return_type";
                }
                """)
            .Commit(0, "Drafted Calculator.Subtract.")
            .Build(0)
            .Call(EngineerSpecialistScript.Worktree + "roslyn_diagnostics", new { key = runId, candidate = 0, path = CalculatorPath })
            .AddMember(0, CalculatorPath, "Calculator", "Subtract", "public static int Subtract(int a, int b) => a - b;")
            .AddMember(0, VectorPath, "Vector2Int", "Dot", Dot)
            .ShipsForApproval(0, "Repaired CS0029 on Calculator.Subtract and added Vector2Int.Dot.")
            .Done("Subtract repaired, Dot added.");

        var roslyn = new WorktreeRoslynAnalyzer();
        await using var services = Services(script, new ModelCalls(), s =>
        {
            s.AddSingleton(configuration);
            s.AddSingleton<IWorkTree>(workTree);
            s.AddSingleton<IEngineerPlanner>(sp => new EngineerPlanner(PlannerServices(sp)));
            s.AddSingleton<IWorkspaceSandbox>(sp => new EngineerBuildVerifier(configuration, sp.GetRequiredService<IConfinedProcessRunner>()));
            s.AddSingleton<ILiveVerifier>(sp => new EngineerLiveVerifier(configuration: configuration, services: sp, sandboxes: new([FakeCandidateSandbox.Healthy()])));
            s.AddSingleton<IWorktreeRoslyn>(roslyn);
        });

        await using var os = TestOS.Local(o => o.Services = services);
        var brain = new BrainId($"inonativev2-{Guid.NewGuid():N}");
        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        os.RegisterEngineering(typeof(CreatorApp));

        // The repo:os brief lets the planner hydrate CodeGraph + WorkingMemory before planning.
        var workingMemory = os.Get<IWorkingMemory>(IWorkingMemory.NeuronIdOf(brain));
        await workingMemory.PutBrief("repo:os", "os MathKit Repository Brief", "project", "Delete LegacyObsoleteMath.cs and keep Calculator and Vector2Int pure value methods.");

        // No slices and no cleanup targets: the planner synthesizes both from the live CodeGraph and the repo:os brief.
        var runs = os.Get<IEngineerRuns>(IEngineerRuns.Key(brain.Value));
        var started = await runs.StartEngineerRun(
            new EngineerDelegationRequest(
                RepoSlug: "os",
                Goal: "Delete LegacyObsoleteMath and implement Subtract on Calculator plus Dot on Vector2Int",
                ParallelInstances: 1,
                Backend: "LocalGit",
                RunId: runId,
                RequirePlanRatification: false,
                Harness: EngineeringHarnessKind.InoNative),
            Ct);
        var flowId = started.FlowId;

        var waitingAtGate = await UntilApprovalGate(os, runs, flowId, Ct);
        Assert.True(
            waitingAtGate.Status == FlowStatus.Waiting && waitingAtGate.CurrentStage == "approval-gate",
            $"Expected CodeGraph + self-repair mission to reach approval-gate, got {waitingAtGate.Status} ({waitingAtGate.CurrentStage}): {waitingAtGate.SummaryText}");
        script.Script.ShouldBeFinished();

        // 1. CodeGraph-hydrated planning: bounded digest, grounded LegacyObsoleteMath cleanup, disjoint slices.
        Assert.NotNull(waitingAtGate.RatifiedPlan);
        Assert.False(string.IsNullOrWhiteSpace(waitingAtGate.RatifiedPlan!.CodeGraphDigest));
        Assert.True(Encoding.UTF8.GetByteCount(waitingAtGate.RatifiedPlan.CodeGraphDigest!) <= RepositoryCodeGraphDigest.MaxBytes);
        Assert.Contains("BRIEF[repo:os]:", waitingAtGate.RatifiedPlan.CodeGraphDigest!, StringComparison.Ordinal);
        Assert.Contains(LegacyPath, waitingAtGate.CleanupTargets!);
        Assert.False(waitingAtGate.RatifiedPlan.DisjointSlicesRule().Broken);
        Assert.Contains(waitingAtGate.DiagnosticsAndTraces, static t => t.StartsWith("plan.codegraph", StringComparison.Ordinal));

        // 2. Self-repair through the specialist: the broken draft's commit was refused by the edit gate naming CS0029, nothing was
        //    built for it, the diagnostics the seat read named the same error, and the fix commit then passed every gate.
        var commits = script.Results(EngineerSpecialistScript.Workbench + "commit");
        Assert.True(commits.Count == 2, Transcript(script));
        AssertRefused(commits[0], Gate.EditPassesGates);
        Assert.Contains("CS0029", commits[0], StringComparison.Ordinal);
        AssertAccepted(commits[1]);
        AssertRefused(script.Results(EngineerSpecialistScript.Workbench + "build")[0], Gate.CandidateCommitted);
        AssertAccepted(script.Results(EngineerSpecialistScript.Workbench + "build")[1]);
        Assert.Contains("CS0029", Assert.Single(script.Results(EngineerSpecialistScript.Worktree + "roslyn_diagnostics")), StringComparison.Ordinal);

        var candidate = Assert.Single(waitingAtGate.Instances);
        Assert.True(candidate.BuildSucceeded);
        Assert.True(candidate.LiveSucceeded);
        Assert.Equal(waitingAtGate.WinningCommitSha, candidate.CommitSha);
        Assert.Equal($"app:engineer:{runId}:{candidate.CommitSha}", waitingAtGate.ConfirmationPlanId);

        // 3. Approve as the person and verify clean remote publication.
        var inbox = os.Get<IConfirmationInbox>(new NeuronId(brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey));
        await inbox.Resolve(waitingAtGate.ConfirmationPlanId!, approve: true);

        var completed = await UntilEnded(os, runs, flowId, Ct);
        Assert.Equal(FlowStatus.Completed, completed.Status);
        var remoteCommitSha = RunGit(bareOrigin, ["rev-parse", completed.PushedRef!]).Trim();
        Assert.Equal(completed.WinningCommitSha, remoteCommitSha);
        var remoteFiles = RunGit(bareOrigin, ["ls-tree", "-r", "--name-only", remoteCommitSha]);
        Assert.DoesNotContain("LegacyObsoleteMath.cs", remoteFiles, StringComparison.Ordinal);
        var remoteCalculator = RunGit(bareOrigin, ["show", $"{remoteCommitSha}:{CalculatorPath}"]);
        Assert.Contains("Subtract(int a, int b) => a - b", remoteCalculator, StringComparison.Ordinal);
        Assert.DoesNotContain("broken_return_type", remoteCalculator, StringComparison.Ordinal);
        Assert.Contains("Dot(", RunGit(bareOrigin, ["show", $"{remoteCommitSha}:{VectorPath}"]), StringComparison.Ordinal);
    }

    // Every call the scripted seat made and what it read back, for a failure message.
    private static string Transcript(EngineerSpecialistScript script)
        => string.Join("\n---\n", script.Script.Calls.Select(static c => $"{c.Name}({c.ArgumentsJson}) -> {c.ResultText}"));

    // Every model turn: how many tools it was offered, the first line of its instructions and the last message it read.
    private static string ModelTranscript(ModelCalls calls)
        => string.Join("\n", calls.All.Select(static c =>
            $"[{c.Tools.Length} tools] {(c.Instructions ?? string.Empty).Split('\n')[0]} | last {c.Messages.LastOrDefault()?.Role}: {(c.Messages.LastOrDefault()?.Text ?? string.Empty).Split('\n')[0]}"));

    // The run drafts the two disjoint slices and the cleanup target here; the person ratifies them.
    private sealed class DisjointTwoSlicePlanner : IEngineerPlanner
    {
        public Task<EngineerTaskPlan> PlanAsync(
            string repositoryId,
            string goal,
            IReadOnlyList<string> allowedExtensions,
            int maxChangedFiles,
            CancellationToken ct = default)
            => Task.FromResult(new EngineerTaskPlan(
                Goal: goal,
                ArchitectureSummary: "Delete LegacyObsoleteMath.cs and implement two disjoint Roslyn slices on Calculator.cs and Vector2Int.cs.",
                CriticReview: "Verified disjoint OwnedPaths across slices and zero compiler warnings.",
                Transcript: [new("User", "user", "Goal", goal)],
                Tasks:
                [
                    new("slice-calc", "Add Subtract to Calculator", "csharp", [CalculatorPath], [], "Add Subtract"),
                    new("slice-vec", "Add Dot to Vector2Int", "csharp", [VectorPath], [], "Add Dot"),
                ],
                CleanupTargets: [LegacyPath],
                Slices:
                [
                    new("slice-calc", "Add Subtract to Calculator", [CalculatorPath], [], AssignedAgentKey: "@engineer"),
                    new("slice-vec", "Add Dot to Vector2Int", [VectorPath], [], AssignedAgentKey: "@engineer"),
                ]));
    }
}
