using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Confirmation;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using DigitalBrain.Flows;
using DigitalBrain.Log;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

internal sealed record EngineerPullRequestContext(
    EngineerTaskPlan? Plan,
    int TotalInstances,
    EngineerInstance Winner,
    EngineerCandidateResult[]? TournamentCandidates = null,
    EngineerVerificationPolicy? Verification = null);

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

// The ports an engineering run calls, each in one place: the worktrees, the edit gates, the build, the approval plan, push, pull
// request and cleanup. EngineerFlow's workbench and steps call them; none of them decides an order.
internal static class EngineerRunPorts
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static readonly TimeSpan DefaultApprovalWindow = TimeSpan.FromHours(48);

    internal static FlowHead BuildHead<TInner>(
        IReadOnlyList<string> stepNames,
        string owner,
        string traceId,
        string? parentFlowId,
        DateTimeOffset started,
        TInner inner,
        string title,
        FlowStatus status,
        IReadOnlyList<string> done,
        DateTimeOffset? ended)
        => new(
            [.. stepNames],
            owner,
            traceId,
            parentFlowId,
            started,
            JsonSerializer.Serialize(inner, Json),
            title,
            status,
            [.. done],
            ended,
            null);

    internal static string ResolveEffectiveRunId(string? explicitRunId, Func<string> grainKeyAccessor)
    {
        if (!string.IsNullOrWhiteSpace(explicitRunId))
        {
            return explicitRunId.Trim();
        }

        try
        {
            return grainKeyAccessor();
        }
        catch (InvalidOperationException)
        {
            return Guid.NewGuid().ToString("N")[..12];
        }
    }

    internal static string BuildPlanId(string prefix, string runId, string commitSha)
    {
        var cleanRun = string.IsNullOrWhiteSpace(runId) ? "run" : runId.Trim();
        if (cleanRun.Length > 40)
        {
            cleanRun = cleanRun[..40];
        }

        return $"{prefix}:{cleanRun}:{commitSha.Trim()}";
    }

    internal static ConfirmationPlan BuildConfirmationPlan(
        string planId,
        string confirmationKind,
        string denyLabel,
        TimeSpan approvalWindow,
        Change selectedChange,
        CommitSha verifiedCommit,
        SelfReviewReport? selfReview = null)
    {
        var sha = verifiedCommit.Value;
        var shortSha = sha[..Math.Min(8, sha.Length)];
        var repoLabel = selectedChange.Tree?.GitHubRepo
            ?? selectedChange.Tree?.RepositoryId
            ?? selectedChange.Repository?.Value
            ?? string.Empty;

        return new ConfirmationPlan(
            Id: planId,
            Action: ConfirmationAction.Other,
            Destructive: true,
            Title: $"Push & open Draft PR on {repoLabel} ({shortSha})?",
            Body: ChangeCard.Body(selectedChange, selfReview),
            ApproveLabel: "Push & Open Draft PR",
            DenyLabel: denyLabel,
            TargetLabel: $"{repoLabel}@{shortSha}")
        {
            RequiresPerson = true,
            Expiry = approvalWindow,
            Kind = confirmationKind,
            Subject = sha,
        };
    }

    internal static async Task<(IReadOnlyList<WorkTreeLease> Leases, FlowSubject Subject)> PrepareWorktreesAsync(
        IWorkTree workTree,
        RepositoryId? repository,
        string goal,
        string runId,
        int instanceCount,
        BranchName? requestedBaseBranch,
        IReadOnlyList<WorkTreeLease> existingLeases,
        string flowId,
        string stepName,
        CancellationToken ct,
        string? requestedBackend = null)
    {
        if (repository is null)
        {
            throw new FlowFailed(stepName, "Repository id is required.");
        }

        if (string.IsNullOrWhiteSpace(goal))
        {
            throw new FlowFailed(stepName, "Goal description is required.");
        }

        var desiredBackend = EngineerRun.NormalizeBackend(requestedBackend) is { } normalized
            && Enum.TryParse<WorkTreeBackendKind>(normalized, ignoreCase: true, out var parsedKind)
            ? (WorkTreeBackendKind?)parsedKind
            : null;

        if (existingLeases.Count == instanceCount && existingLeases.All(static l => Directory.Exists(l.TreePath)))
        {
            foreach (var existing in existingLeases)
            {
                await WorkTreeService.VerifyTripleGitLockAsync(existing, ct).ConfigureAwait(true);
            }

            var alignedExisting = desiredBackend is { } keepKind
                ? existingLeases.Select(l => l.Backend == keepKind ? l : l with { Backend = keepKind }).ToArray()
                : existingLeases;
            return (alignedExisting, new FlowSubject(flowId, $"{repository.Value}:{alignedExisting[0].BranchName}"));
        }

        IReadOnlyList<WorkTreeLease> leases = instanceCount == 1
            ? [await Task.Run(() => workTree.PrepareAsync(repository, runId, goal, requestedBaseBranch, ct), ct).ConfigureAwait(true)]
            : await Task.Run(() => workTree.PrepareParallelAsync(repository, runId, goal, instanceCount, requestedBaseBranch, ct), ct).ConfigureAwait(true);

        if (desiredBackend is { } overrideKind)
        {
            leases = leases.Select(l => l.Backend == overrideKind ? l : l with { Backend = overrideKind }).ToArray();
        }

        return (leases, new FlowSubject(flowId, $"{leases[0].RepositoryId}:{leases[0].BranchName}"));
    }

    internal static void EnsureCardAcceptsDiff(
        Func<ChangeSet, Change> previewChangeFactory,
        ChangeSet committed,
        string stepName)
    {
        if (CardRefusal(previewChangeFactory, committed) is { } refusal)
        {
            throw new FlowFailed(stepName, refusal);
        }
    }

    // The change card must be able to show the committed diff; the preview is built from the commit without its diff.
    internal static string? CardRefusal(Func<ChangeSet, Change> previewChangeFactory, ChangeSet committed)
    {
        var metadataWithoutDiff = ChangeSet.Create(
            committed.Commit,
            committed.ChangedFiles,
            string.Empty,
            committed.Additions,
            committed.Deletions);
        return ChangeCard.Refusal(previewChangeFactory(metadataWithoutDiff), committed.HostRenderedDiff);
    }

    internal static (string PlanId, DateTimeOffset Expires) PrepareApprovalGate(
        Change selectedChange,
        ChangeSet? commit,
        string planPrefix,
        string runId,
        DateTimeOffset now,
        TimeSpan approvalWindow,
        string stepName)
    {
        if (commit is null)
        {
            throw new FlowFailed(stepName, "Cannot enter approval-gate without a verified CommitSha.");
        }

        if (ChangeCard.Refusal(selectedChange, commit.HostRenderedDiff) is { } refusal)
        {
            throw new FlowFailed(stepName, refusal);
        }

        var planId = BuildPlanId(planPrefix, runId, commit.Commit.Value);
        return (planId, now.Add(approvalWindow));
    }

    internal static async Task<(string ApprovedBy, CommitSha Commit, string PushedRef)> ExecutePushAsync(
        IWorkTree workTree,
        IConfirmationRequests confirmationRequests,
        WorkTreeLease? lease,
        ChangeSet? commit,
        string planId,
        Func<ConfirmationResult?, CommitSha, string> ensureCanPublish,
        CancellationToken ct,
        IRepository? repository = null)
    {
        var activeLease = lease ?? throw new FlowFailed("push", "Worktree lease is missing.");
        var verifiedCommit = commit ?? throw new FlowFailed("push", "Verified CommitSha is missing.");

        var outcome = await confirmationRequests.Outcome(planId).ConfigureAwait(true);
        var humanApprover = ensureCanPublish(outcome, verifiedCommit.Commit);

        if (repository is not null)
        {
            var localWorktreePath = !string.IsNullOrWhiteSpace(activeLease.TreePath) && Directory.Exists(activeLease.TreePath)
                ? activeLease.TreePath
                : null;
            await repository.PushBranch(new PushBranchRequest(
                activeLease.BranchName,
                verifiedCommit.Commit.Value,
                Force: false,
                LocalWorktreePath: localWorktreePath)).ConfigureAwait(true);
            return (humanApprover, verifiedCommit.Commit, $"refs/heads/{activeLease.BranchName}");
        }

        var pushedRef = await Task.Run(() => workTree.PushAsync(activeLease, verifiedCommit.Commit, ct), ct).ConfigureAwait(true);

        return (humanApprover, verifiedCommit.Commit, pushedRef);
    }

    internal static async Task<string?> ExecutePullRequestAsync(
        IWorkTree workTree,
        WorkTreeLease? lease,
        ChangeSet? commit,
        string? approverId,
        string? planId,
        string goal,
        string? summary,
        string? modelId,
        EngineerPullRequestContext? engineerContext,
        CancellationToken ct,
        IRepository? repository = null)
    {
        var activeLease = lease ?? throw new FlowFailed("pr", "Worktree lease is missing.");
        var verifiedCommit = commit ?? throw new FlowFailed("pr", "Verified CommitSha is missing.");
        var humanApprover = approverId ?? throw new FlowFailed("pr", "Human approver is missing.");

        var prTitle = ChangePolicy.BuildPrTitle(goal);
        var prBody = BuildPullRequestBody(goal, summary, modelId, verifiedCommit, humanApprover, planId, engineerContext);

        if (repository is not null)
        {
            var baseBranch = string.IsNullOrWhiteSpace(activeLease.BaseBranch) ? "main" : activeLease.BaseBranch;
            var created = await repository.CreatePullRequest(new CreatePullRequest(
                Title: prTitle,
                HeadBranch: activeLease.BranchName,
                BaseBranch: baseBranch,
                Body: prBody,
                Draft: true)).ConfigureAwait(true);
            return created.Url;
        }

        return await Task.Run(
            () => workTree.CreateDraftPullRequestAsync(activeLease, prTitle, prBody, ct),
            ct).ConfigureAwait(true);
    }

    // Each lease is cleaned exactly once per worktree port, whoever asks first: a run's publish or failure path, or the Paired-PC
    // executor abandoning a run. Two owners racing (a run failing while the executor gives up on it) clean it once. A lease is the
    // whole record, so a worktree prepared again for the same run is a new lease. A cleanup that throws releases its claim.
    private static readonly ConditionalWeakTable<IWorkTree, ConcurrentDictionary<WorkTreeLease, byte>> Cleaned = new();

    private static WorkTreeLease[] Claim(IWorkTree workTree, IEnumerable<WorkTreeLease> leases)
    {
        var claimed = Cleaned.GetValue(workTree, static _ => new ConcurrentDictionary<WorkTreeLease, byte>());
        return [.. leases.Distinct().Where(lease => claimed.TryAdd(lease, 0))];
    }

    private static void Release(IWorkTree workTree, IEnumerable<WorkTreeLease> leases)
    {
        if (Cleaned.TryGetValue(workTree, out var claimed))
        {
            foreach (var lease in leases) { claimed.TryRemove(lease, out _); }
        }
    }

    internal static async Task CleanupOnceAsync(IWorkTree workTree, IReadOnlyList<WorkTreeLease> leases, CancellationToken ct)
    {
        var mine = Claim(workTree, leases);
        if (mine.Length == 0)
        {
            return;
        }

        try
        {
            if (mine.Length == 1)
            {
                await workTree.CleanupAsync(mine[0], ct).ConfigureAwait(true);
            }
            else
            {
                await workTree.CleanupParallelAsync(mine, ct).ConfigureAwait(true);
            }
        }
        catch
        {
            Release(workTree, mine);
            throw;
        }
    }

    internal static Task ExecuteCleanupAsync(
        IWorkTree workTree,
        IReadOnlyList<WorkTreeLease> activeLeases,
        CancellationToken ct)
        => activeLeases.Count == 0 ? Task.CompletedTask : Task.Run(() => CleanupOnceAsync(workTree, activeLeases, ct), ct);

    internal static async Task CleanupFailedLeasesBestEffortAsync(
        IWorkTree workTree,
        IReadOnlyList<WorkTreeLease> activeLeases,
        bool alreadyCleaned,
        ILogger logger)
    {
        if (alreadyCleaned || activeLeases.Count == 0)
        {
            return;
        }

        try
        {
            await CleanupOnceAsync(workTree, activeLeases, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception cleanupEx) when (cleanupEx is not OperationCanceledException)
        {
            logger.LogSwallowed(cleanupEx, "Best-effort worktree cleanup after failed pipeline step.");
        }
    }

    internal static string BuildPullRequestBody(
        string goal,
        string? summary,
        string? modelId,
        ChangeSet verifiedCommit,
        string approverId,
        string? planId,
        EngineerPullRequestContext? engineerContext)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Summary");
        var cleanSummary = ChangePolicy.SanitizeCommitText(summary);
        sb.AppendLine(string.IsNullOrWhiteSpace(cleanSummary) ? ChangePolicy.SanitizeCommitText(goal) : cleanSummary);

        if (engineerContext?.Plan is { } plan)
        {
            sb.AppendLine();
            sb.AppendLine("## Architecture & Plan");
            sb.AppendLine($"- **Architect:** {ChangePolicy.SanitizeCommitText(plan.ArchitectureSummary)}");
            sb.AppendLine($"- **Critic:** {ChangePolicy.SanitizeCommitText(plan.CriticReview)}");
            sb.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"- **Tasks Completed ({engineerContext.Winner.CompletedTaskIds.Length}/{plan.Tasks.Length}):** {string.Join(", ", engineerContext.Winner.CompletedTaskIds)}"));
        }

        sb.AppendLine();
        sb.AppendLine("## Verification & Provenance");
        sb.AppendLine($"- **Goal:** {ChangePolicy.SanitizeCommitText(goal)}");
        sb.AppendLine($"- **Commit:** `{verifiedCommit.Commit.Value}`");

        if (engineerContext is { } ctx)
        {
            var winnerScore = ctx.Winner.EffectiveScore;
            sb.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"- **Parallel Candidates:** `{ctx.TotalInstances}` (selected candidate `w{ctx.Winner.InstanceIndex + 1}` / `#{ctx.Winner.InstanceIndex}`, strategy `{ctx.Winner.EffectiveStrategy}`, score `{winnerScore.TotalScore}`, lease `{ctx.Winner.Lease?.EffectiveLeaseId}`, backend `{ctx.Winner.Lease?.Backend}`)"));

            if (ctx.TournamentCandidates is { Length: > 1 } ranked)
            {
                sb.AppendLine("- **Candidate Tournament Scoreboard:**");
                foreach (var c in ranked.OrderBy(static c => c.Rank))
                {
                    var shortSha = c.Score.CommitSha is { Length: >= 8 } sha ? sha[..8] : "none";
                    sb.AppendLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"  - Rank #{c.Rank}: `w{c.InstanceIndex + 1}` (`{c.Strategy}`) — Score `{c.Score.TotalScore}`, Δ`{c.Score.ChangedLines}` lines, `{shortSha}`{(c.IsSelected ? " **[SELECTED]**" : string.Empty)}"));
                }
            }
        }

        var files = verifiedCommit.ChangedFiles;
        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"- **Files ({files.Length}):** {string.Join(", ", files.Select(static f => $"`{f.Value}`"))}"));

        if (engineerContext?.Winner.Build is { } build)
        {
            sb.AppendLine($"- **Build & Test:** {ChangePolicy.SanitizeCommitText(build.Summary)}");
        }

        if (engineerContext?.Winner.Live is { } live)
        {
            sb.AppendLine($"- **Live Verify:** {ChangePolicy.SanitizeCommitText(live.Summary)}");
        }

        if (engineerContext?.Winner.SelfReview is { } selfReview)
        {
            sb.AppendLine($"- **Local Self-Review:** {ChangePolicy.SanitizeCommitText(selfReview.Summary)}");
        }

        if (engineerContext?.Verification is { SkipsAny: true } skippedPolicy)
        {
            sb.AppendLine($"- **Verification skipped:** {string.Join(", ", skippedPolicy.SkippedGates.Select(static gate => $"`{gate}`"))} (switched off by `{skippedPolicy.SkippedBy ?? "the starter"}` when the run was started)");
        }

        if (engineerContext?.Verification is { LiveVerifyNotAvailable: true })
        {
            sb.AppendLine("- **Not live-verified:** `live-verify` did not run because no live environment is available on the installation that made this change; it was not checked against a running system.");
        }

        sb.AppendLine($"- **Approved by Person:** `{approverId}` (plan `{planId}`)");
        if (!string.IsNullOrWhiteSpace(modelId))
        {
            sb.AppendLine($"- **Model:** `{modelId}`");
        }

        return sb.ToString().Trim();
    }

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

}
