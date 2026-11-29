using System.Globalization;
using DigitalBrain;
using DigitalBrain.Log;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

// What the gates after an edit need: the Roslyn analyzer, the brain's UI introspector when one is hosted, and the policy
// that confines the paths they read.
internal sealed record EngineerEditGates(IWorktreeRoslyn Roslyn, IUiIntrospector? UiIntrospector, ChangePolicy Policy);

// The verdict of the gates on one edit. Diagnostics is null when the edit changed no live C# file, so nothing was analyzed.
internal sealed record EngineerEditGate(RepoPath[] Touched, WorktreeDiagnostic[]? Diagnostics, string? Refusal);

// One engineering run as the per-candidate stages see it: who runs it, what it was asked, the harness it runs on and the
// gates every edit passes. EngineerFlow builds it per step; the Paired-PC executor builds it once.
internal sealed record EngineerInstanceRun(
    string FlowId,
    string RunId,
    BrainId? Brain,
    RepositoryId? Repository,
    string Goal,
    BranchName? RequestedBaseBranch,
    EngineeringHarnessKind HarnessKind,
    int TotalInstances,
    RatifiedPlan Plan,
    string? BrainContext,
    IEngineeringHarness Harness,
    IWorkTree WorkTree,
    EngineerEditGates Gates,
    Func<OperationProgressed, Task>? OnProgress);

/// <summary>
/// The per-candidate stages of <see cref="EngineerFlow"/>, shared with the Paired-PC executor: implement-tasks (harness edit,
/// edit gates, commit, change card) and build-and-test (verify, bounded repair rounds).
/// </summary>
internal static partial class EngineerPipelineStages
{
    private static readonly ILogger StageLog = OsConsoleLog.For<EngineerFlow>();

    // Every harness's edit passes the same gates before it is committed or amended: no Roslyn error in a changed C# file,
    // and every changed aggregate screen keeps a healthy UI state graph.
    internal static async Task<EngineerEditGate> GateEditAsync(
        EngineerEditGates gates,
        string worktreePath,
        IReadOnlyList<string> touchedFiles,
        IReadOnlyCollection<string> deletedFiles,
        CancellationToken ct)
    {
        var touched = touchedFiles
            .Select(static raw => RepoPath.TryParse(raw, out var parsed) ? parsed : null)
            .OfType<RepoPath>()
            .Distinct()
            .OrderBy(static p => p.Value, StringComparer.Ordinal)
            .ToArray();
        var liveCSharp = touched
            .Where(p => p.IsCSharp && !deletedFiles.Contains(p.Value, StringComparer.OrdinalIgnoreCase))
            .Select(static p => p.Value)
            .ToArray();
        if (liveCSharp.Length == 0)
        {
            return new EngineerEditGate(touched, null, null);
        }

        var diagnostics = (await gates.Roslyn.AnalyzeAsync(worktreePath, liveCSharp, ct).ConfigureAwait(false)).ToArray();
        if (diagnostics.FirstOrDefault(static d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase)) is { } error)
        {
            return new EngineerEditGate(touched, diagnostics, $"Roslyn error {error.Id} in {error.FilePath}:{error.Line}: {error.Message}");
        }

        var screens = await new InoCodeOrchestrator(gates.Roslyn, gates.Policy)
            .VerifyModifiedScreensAsync(worktreePath, liveCSharp, gates.UiIntrospector, ct)
            .ConfigureAwait(false);
        return new EngineerEditGate(touched, diagnostics, screens.Succeeded ? null : string.Join("; ", screens.Violations));
    }

    internal static EngineeringHarnessRequest HarnessRequest(
        EngineerInstanceRun run,
        EngineerInstance instance,
        WorkTreeLease lease,
        string goal,
        RatifiedPlan plan)
    {
        var (_, strategyLabel, strategyLens) = EngineerCandidateStrategies.ForCandidate(instance.InstanceIndex);
        return new EngineeringHarnessRequest(
            FlowId: run.FlowId,
            RunId: run.RunId,
            RepositoryId: run.Repository?.Value ?? lease.RepositoryId,
            Goal: goal,
            WorktreeId: lease.EffectiveLeaseId,
            WorktreePath: lease.TreePath,
            InstanceIndex: instance.InstanceIndex,
            TotalInstances: run.TotalInstances,
            Strategy: instance.EffectiveStrategy,
            StrategyLabel: strategyLabel,
            StrategyPromptLens: strategyLens,
            Harness: run.HarnessKind,
            RatifiedPlan: plan,
            Brain: run.Brain,
            BaseBranch: lease.BaseBranch,
            SourceRepositoryPath: lease.SourceRepoPath,
            BrainContext: run.BrainContext);
    }

    // implement-tasks for one candidate: the harness edits, the gates judge the edit, the worktree commits it and the
    // change card must accept the diff. A failure marks the candidate failed with its reason; it never throws.
    internal static async Task<EngineerInstance> ImplementAsync(EngineerInstanceRun run, EngineerInstance instance, CancellationToken ct)
    {
        var lease = instance.Lease ?? throw new InvalidOperationException($"WorkTreeLease missing on instance {instance.InstanceIndex}.");
        if (instance.Commit is not null)
        {
            return instance.WithComputedScore();
        }

        var failed = instance with { Harness = run.HarnessKind, Strategy = instance.EffectiveStrategy, Status = "failed" };
        try
        {
            var result = await run.Harness.ExecuteAsync(HarnessRequest(run, instance, lease, run.Goal, run.Plan), run.OnProgress, ct).ConfigureAwait(false);
            var edited = failed with
            {
                CompletedTaskIds = result.CompletedSlices
                    .Where(static s => string.Equals(s.Status, "completed", StringComparison.OrdinalIgnoreCase))
                    .Select(static s => s.SliceId)
                    .Order(StringComparer.Ordinal)
                    .ToArray(),
                Slices = result.CompletedSlices,
                DeletedFiles = result.DeletedFiles,
            };
            if (!result.Succeeded)
            {
                return (edited with { FailureDetail = result.FailureDetail ?? "Engineering harness execution failed." }).WithComputedScore();
            }

            var gate = await GateEditAsync(run.Gates, lease.TreePath, result.TouchedFiles, result.DeletedFiles, ct).ConfigureAwait(false);
            edited = edited with { RoslynDiagnostics = gate.Diagnostics ?? [] };
            if (gate.Refusal is { } refusal)
            {
                return (edited with { FailureDetail = refusal }).WithComputedScore();
            }

            var committed = await run.WorkTree.VerifyAndCommitAsync(lease, ChangePolicy.BuildCommitMessage(run.Goal, result.Summary), ct).ConfigureAwait(false);
            if (run.Repository is { } repository
                && CardRefusal(
                    metadata => Change.Start(run.RunId, repository, run.Goal, run.RequestedBaseBranch)
                        .WithWorkTree(string.IsNullOrWhiteSpace(run.RunId) ? lease.RunId : run.RunId, lease)
                        .WithCoderEdit(new CoderEditResult(result.Summary, result.TouchedFiles, result.ModelId))
                        .WithCommit(metadata),
                    committed) is { } cardRefusal)
            {
                return (edited with { FailureDetail = cardRefusal }).WithComputedScore();
            }

            return (edited with
            {
                Edit = new CoderEdit(result.Summary, result.ModelId, gate.Touched),
                Commit = committed,
                Status = "implemented",
                FailureDetail = null,
            }).WithComputedScore();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StageLog.LogSwallowed(ex, $"engineer worktree instance #{instance.InstanceIndex} implementation failed");
            return (failed with { FailureDetail = ex.Message }).WithComputedScore();
        }
    }

    // build-and-test for one candidate: verify, and while it fails run up to MaxBuildRepairRounds repair edits through the
    // same harness and gates, amending the commit after each accepted repair.
    internal static async Task<EngineerInstance> BuildAndRepairAsync(
        EngineerInstanceRun run,
        EngineerInstance instance,
        WorkspaceSandboxRouter sandboxes,
        CancellationToken ct)
    {
        if (instance.Commit is null || instance.Lease is null || instance.Build is { Succeeded: true })
        {
            return instance.WithComputedScore();
        }

        var current = instance;
        var report = await VerifyBuildAsync(sandboxes, current, ct).ConfigureAwait(false);
        var ownedPaths = OwnedPaths(run.Plan, []);
        for (var round = 1; !report.Succeeded && round <= EngineerFlow.MaxBuildRepairRounds; round++)
        {
            ct.ThrowIfCancellationRequested();
            var repairGoal = BuildRepairGoalPrompt(run.Goal, round, report);
            var slice = RepairSlice(
                string.Create(CultureInfo.InvariantCulture, $"build-repair-r{round}"),
                string.Create(CultureInfo.InvariantCulture, $"Build & test repair round {round}/{EngineerFlow.MaxBuildRepairRounds}"),
                string.Create(CultureInfo.InvariantCulture, $"ino.repair-r{round}"),
                ownedPaths,
                repairGoal);
            (current, _) = await RepairAsync(run, current, repairGoal, slice, ct).ConfigureAwait(false);
            report = await VerifyBuildAsync(sandboxes, current, ct).ConfigureAwait(false);
        }

        return (current with
        {
            Build = report,
            Status = report.Succeeded ? "built" : "failed",
            FailureDetail = report.Succeeded ? null : report.Summary,
        }).WithComputedScore();
    }

    // One repair edit on a candidate that already has a commit: the harness runs a single-slice plan, the gates judge it,
    // and an accepted edit amends the commit. A rejected or failed repair leaves the candidate as it was.
    internal static async Task<(EngineerInstance Instance, bool Amended)> RepairAsync(
        EngineerInstanceRun run,
        EngineerInstance current,
        string repairGoal,
        EngineerTaskSlice repairSlice,
        CancellationToken ct)
    {
        var lease = current.Lease ?? throw new InvalidOperationException($"WorkTreeLease missing on instance {current.InstanceIndex}.");
        var commit = current.Commit ?? throw new InvalidOperationException($"Instance {current.InstanceIndex} has no commit to repair.");
        try
        {
            var plan = run.Plan with { Goal = repairGoal, CleanupTargets = [], Slices = [repairSlice] };
            var result = await run.Harness.ExecuteAsync(HarnessRequest(run, current, lease, repairGoal, plan), run.OnProgress, ct).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return (current, false);
            }

            var gate = await GateEditAsync(run.Gates, lease.TreePath, result.TouchedFiles, [.. result.DeletedFiles, .. current.DeletedFiles ?? []], ct).ConfigureAwait(false);
            if (gate.Refusal is not null)
            {
                return (current, false);
            }

            var amended = await run.WorkTree.VerifyAndAmendAsync(lease, commit.Commit, ChangePolicy.BuildCommitMessage(run.Goal, result.Summary), ct).ConfigureAwait(false);
            return (current with
            {
                Edit = new CoderEdit(result.Summary, result.ModelId, gate.Touched),
                RoslynDiagnostics = gate.Diagnostics ?? current.RoslynDiagnostics ?? [],
                Commit = amended,
            }, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StageLog.LogSwallowed(ex, $"engineer worktree instance #{current.InstanceIndex} repair '{repairSlice.SliceId}' failed");
            return (current, false);
        }
    }

    internal static EngineerTaskSlice RepairSlice(string sliceId, string title, string agentKey, string[] ownedPaths, string instructions)
        => new(
            SliceId: sliceId,
            Title: title,
            OwnedPaths: ownedPaths,
            DependsOnSliceIds: [],
            Status: "pending",
            Percent: 0,
            AssignedAgentKey: agentKey,
            Language: "csharp",
            Instructions: instructions);

    internal static string[] OwnedPaths(RatifiedPlan plan, IEnumerable<string> alsoOwned)
        => (plan.Slices ?? [])
            .SelectMany(static s => s.OwnedPaths ?? [])
            .Concat(alsoOwned)
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    // The built-in local build gets the lease, so a container-volume worktree builds in its volume; any other adapter gets
    // the tree path.
    internal static async Task<EngineerBuildReport> VerifyBuildAsync(WorkspaceSandboxRouter sandboxes, EngineerInstance instance, CancellationToken ct)
    {
        var lease = instance.Lease ?? throw new InvalidOperationException($"WorkTreeLease missing on instance {instance.InstanceIndex}.");
        var changedPaths = instance.Commit?.ChangedFiles.Select(static f => f.Value).ToArray() ?? [];
        foreach (var sandbox in sandboxes.Adapters)
        {
            var report = sandbox is EngineerBuildVerifier local
                ? await local.VerifyAsync(lease, changedPaths, ct).ConfigureAwait(false)
                : await sandbox.Build(lease.TreePath, changedPaths, ct).ConfigureAwait(false);
            if (report is not null) { return report; }
        }

        throw new InvalidOperationException("No workspace sandbox builds worktrees in this installation.");
    }

    private static string BuildRepairGoalPrompt(string originalGoal, int repairRound, EngineerBuildReport report)
    {
        var diagnosticsBlock = report.Diagnostics is { Length: > 0 }
            ? string.Join("\n", report.Diagnostics.Take(25).Select(static d => $"- {d}"))
            : $"- {report.Summary}";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{originalGoal}\n\n[Build & Test Repair — Round {repairRound}/{EngineerFlow.MaxBuildRepairRounds}]\nPrevious build/test verification failed: {report.Summary}\nDiagnostics:\n{diagnosticsBlock}\nFix all reported compiler errors and failing tests inside the worktree.");
    }
}
