using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Log;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

/// <summary>
/// Paired-PC engineering: runs the <see cref="EngineerPipelineStages"/> of <see cref="EngineerFlow"/> for one candidate on
/// this Desktop PC (plan, isolated worktree, harness edit with the shared edit gates and change card, build-and-test with
/// repair rounds, live verification) and streams each stage back to Cloud as <see cref="EngineeringStreamChunk"/>. It always
/// stops at <c>approval-gate</c> with a SHA-locked <see cref="ConnectedEngineeringChangeSet"/> and receipt: pushing and the
/// Draft PR stay with the person in Cloud.
/// </summary>
internal sealed class LocalConnectedEngineeringExecutor(
    IWorkTree workTree,
    IEngineerPlanner planner,
    IEngineerBuildVerifier buildVerifier,
    EngineeringHarnesses harnesses,
    IWorktreeRoslyn roslyn,
    IEngineerCandidateHostVerifier? candidateHostVerifier = null,
    ILiveVerifier? liveVerifier = null,
    INeuronProxies? proxies = null,
    MachineId? thisMachine = null,
    ILogger<LocalConnectedEngineeringExecutor>? logger = null,
    TimeProvider? clock = null) : IStreamingLocalEngineeringExecutor
{
    private static readonly string[] DefaultAllowedExtensions =
    [
        ".cs", ".csproj", ".props", ".targets", ".json", ".md", ".txt", ".yml", ".yaml", ".dart", ".ts", ".tsx",
    ];

    private const int DefaultMaxChangedFiles = 24;
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(15);

    private readonly ILogger _logger = (ILogger?)logger ?? OsConsoleLog.For<LocalConnectedEngineeringExecutor>();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<ConnectedEngineeringResponse> ExecuteAsync(
        ConnectedEngineeringRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ConnectedEngineeringResponse? terminal = null;
        string? lastError = null;

        await foreach (var chunk in ExecuteStreamingAsync(request, ct).ConfigureAwait(false))
        {
            if (!string.IsNullOrWhiteSpace(chunk.Error))
            {
                lastError = chunk.Error;
            }

            if (chunk.Result is not null)
            {
                terminal = chunk.Result;
            }
        }

        return terminal ?? new ConnectedEngineeringResponse(
            Ok: false,
            RunId: request.RunId,
            Error: lastError ?? "Connected engineering execution completed without a terminal result.",
            ExecutedByMachineId: thisMachine?.Value);
    }

    public async IAsyncEnumerable<EngineeringStreamChunk> ExecuteStreamingAsync(
        ConnectedEngineeringRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var runId = string.IsNullOrWhiteSpace(request.RunId)
            ? Guid.NewGuid().ToString("N")[..12]
            : request.RunId.Trim();
        var flowId = $"connected-pc/{runId}";
        var repoSlug = string.IsNullOrWhiteSpace(request.RepoSlug) ? "os" : request.RepoSlug.Trim();
        var goal = request.Goal?.Trim() ?? string.Empty;
        var diagnostics = new List<string>();
        var timeoutSeconds = Math.Clamp(request.TimeoutSeconds, 15, 900);

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), _clock);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var execCt = linkedCts.Token;
        var stage = new StageRunner(_logger, runId, timeoutSeconds, timeoutCts, ct);

        EngineeringStreamChunk Fail(string stageName, string error) => new(
            Stage: stageName,
            Done: true,
            Error: error,
            Result: new ConnectedEngineeringResponse(
                Ok: false,
                RunId: runId,
                Stage: stageName,
                DiagnosticsAndTraces: diagnostics.Count > 0 ? [.. diagnostics] : null,
                Error: error,
                ExecutedByMachineId: thisMachine?.Value));

        WorkTreeLease? lease = null;
        var succeeded = false;
        try
        {
            if (string.IsNullOrWhiteSpace(goal))
            {
                yield return Fail(EngineerPipelineStages.Plan, "Connected engineering requires a non-empty goal.");
                yield break;
            }

            RepositoryId? repository;
            try
            {
                repository = RepositoryId.Parse(repoSlug);
                _ = workTree.ResolveRepository(repository);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Could not resolve repository '{RepoSlug}' on Paired PC.", repoSlug);
                repository = null;
                diagnostics.Add(ex.Message);
            }

            if (repository is null)
            {
                yield return Fail(EngineerPipelineStages.Plan, $"Could not resolve repository '{repoSlug}' on Paired PC: {diagnostics.LastOrDefault()}");
                yield break;
            }

            yield return new EngineeringStreamChunk(
                Stage: EngineerPipelineStages.Plan,
                Progress: $"Planning '{goal}' on Paired PC for repository '{repository.Value}'...");
            var (plan, planError) = await stage.RunAsync(
                EngineerPipelineStages.Plan,
                () => planner.PlanAsync(repository.Value, goal, DefaultAllowedExtensions, DefaultMaxChangedFiles, execCt)).ConfigureAwait(false);
            if (plan is null)
            {
                yield return Fail(EngineerPipelineStages.Plan, planError ?? "Planning returned no plan on Paired PC.");
                yield break;
            }

            var slices = TryDeserializeSlices(request.SlicesJson) ?? EngineerTaskSlices.FromTaskPlan(plan);
            diagnostics.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"plan.connected-pc · {plan.Tasks.Length} task(s), {slices.Length} slice(s), harness={request.Harness}"));

            yield return new EngineeringStreamChunk(
                Stage: EngineerPipelineStages.PrepareWorktree,
                Progress: $"Preparing isolated git worktree for run '{runId}'...");
            var requestedBase = string.IsNullOrWhiteSpace(request.RequestedBaseBranch) ? null : BranchName.FromRequestedBase(request.RequestedBaseBranch);
            var (leases, worktreeError) = await stage.RunAsync(EngineerPipelineStages.PrepareWorktree, async () =>
                (await EngineerPipelineStages.PrepareWorktreesAsync(
                    workTree, repository, goal, runId, instanceCount: 1, requestedBase, [], flowId, EngineerPipelineStages.PrepareWorktree, execCt).ConfigureAwait(false)).Leases).ConfigureAwait(false);
            lease = leases?.FirstOrDefault();
            if (lease is null)
            {
                yield return Fail(EngineerPipelineStages.PrepareWorktree, worktreeError ?? "Worktree preparation returned no lease.");
                yield break;
            }

            // The relay ratified the plan in Cloud; this PC runs it as one candidate through the same stages as EngineerFlow.
            var run = new EngineerInstanceRun(
                FlowId: flowId,
                RunId: runId,
                Brain: new DigitalBrain.BrainId(request.BrainId),
                Repository: repository,
                Goal: goal,
                RequestedBaseBranch: requestedBase,
                HarnessKind: request.Harness,
                TotalInstances: 1,
                Plan: new RatifiedPlan(
                    Goal: goal,
                    ArchitectureSummary: plan.ArchitectureSummary,
                    CleanupTargets: request.CleanupTargets ?? plan.CleanupTargets ?? [],
                    Slices: slices,
                    Ratified: true,
                    RatifiedBy: "connected-pc-relay",
                    RatifiedAt: _clock.GetUtcNow(),
                    Harness: request.Harness,
                    CodeGraphDigest: plan.CodeGraphDigest),
                BrainContext: null,
                Harness: harnesses.For(request.Harness),
                WorkTree: workTree,
                Gates: new EngineerEditGates(roslyn, UiIntrospectorFor(request.BrainId), ChangePolicy.ForRepository(repository.Value)),
                OnProgress: null);

            yield return new EngineeringStreamChunk(
                Stage: EngineerPipelineStages.ImplementTasks,
                Progress: $"Executing slice edits in isolated worktree '{lease.BranchName}'...");
            var (implemented, implementError) = await stage.RunAsync(
                EngineerPipelineStages.ImplementTasks,
                () => EngineerPipelineStages.ImplementAsync(run, new EngineerInstance(0, lease, []), execCt)).ConfigureAwait(false);
            if (implemented?.Commit is not { } changeSet)
            {
                yield return Fail(EngineerPipelineStages.ImplementTasks, implementError ?? implemented?.FailureDetail ?? "No verified commit produced on Paired PC.");
                yield break;
            }

            diagnostics.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"commit.sha-locked · {changeSet.Commit.Value} ({changeSet.ChangedFiles.Length} file(s), +{changeSet.Additions}/-{changeSet.Deletions})"));

            yield return new EngineeringStreamChunk(
                Stage: EngineerPipelineStages.BuildAndTest,
                Progress: $"Running build and test verification for commit {ShortSha(changeSet.Commit.Value)}...");
            var (built, buildError) = await stage.RunAsync(
                EngineerPipelineStages.BuildAndTest,
                () => EngineerPipelineStages.BuildAndRepairAsync(run, implemented, buildVerifier, execCt)).ConfigureAwait(false);
            if (built?.Build is { Summary: { Length: > 0 } buildSummary })
            {
                diagnostics.Add(buildSummary);
            }

            if (built is not { Build.Succeeded: true, Commit: { } verified })
            {
                yield return Fail(EngineerPipelineStages.BuildAndTest, buildError ?? built?.FailureDetail ?? "Build verification failed on Paired PC.");
                yield break;
            }

            // Fail closed when no live verifier is configured on this Paired PC.
            if (candidateHostVerifier is not { IsConfigured: true } && liveVerifier is null)
            {
                const string unconfigured = "live-verify-unconfigured: No live verifier (CandidateLiveVerifier or ILiveVerifier) is configured on this Paired PC; fail-closed refusal.";
                diagnostics.Add(unconfigured);
                yield return Fail(EngineerPipelineStages.LiveVerify, unconfigured);
                yield break;
            }

            var commitSha = verified.Commit.Value;
            var changedFiles = verified.ChangedFiles.Select(static f => f.Value).ToArray();
            var hostKind = candidateHostVerifier is { IsConfigured: true } candidates ? candidates.HostKind : "LocalLiveVerifier";
            yield return new EngineeringStreamChunk(
                Stage: EngineerPipelineStages.LiveVerify,
                Progress: $"Running live verification ({hostKind}) for commit {ShortSha(commitSha)}...");
            var (liveReport, liveError) = await stage.RunAsync(
                EngineerPipelineStages.LiveVerify,
                () => VerifyLiveAsync(lease.TreePath, goal, changedFiles, commitSha, request.BrainId, execCt)).ConfigureAwait(false);
            if (liveReport is not null)
            {
                diagnostics.AddRange(liveReport.TraceSummaries.Prepend(liveReport.Summary).Where(static line => !string.IsNullOrWhiteSpace(line)));
            }

            if (liveReport is not { Succeeded: true })
            {
                yield return Fail(EngineerPipelineStages.LiveVerify, liveError ?? liveReport?.Summary ?? "Live verification failed on Paired PC.");
                yield break;
            }

            // Always pause at approval-gate: never push or open a PR from the Paired PC, whatever the request asked.
            var summaryText = string.Create(
                CultureInfo.InvariantCulture,
                $"Paired PC verified commit `{commitSha}` ({changedFiles.Length} file(s), +{verified.Additions}/-{verified.Deletions}) via `{hostKind}` ($0 Azure compute) and paused at `approval-gate` for human Draft PR approval.");
            var response = new ConnectedEngineeringResponse(
                Ok: true,
                RunId: runId,
                FlowId: flowId,
                Stage: EngineerPipelineStages.ApprovalGate,
                PausedAtApprovalGate: true,
                ChangeSet: new ConnectedEngineeringChangeSet(
                    CommitSha: commitSha,
                    BaseSha: lease.BaseCommitSha,
                    BranchName: lease.BranchName,
                    Repository: repository.Value,
                    ChangedFiles: changedFiles,
                    Additions: verified.Additions,
                    Deletions: verified.Deletions,
                    UnifiedDiff: verified.HostRenderedDiff),
                Receipt: new EngineerVerificationReceipt(
                    CommitSha: commitSha,
                    PullRequestUrl: null,
                    PushedRef: null,
                    BuildVerified: true,
                    LiveVerified: true,
                    CandidateHostKind: $"ConnectedPC/{hostKind}",
                    VerificationSummary: liveReport.Summary ?? built.Build.Summary),
                DiagnosticsAndTraces: [.. diagnostics],
                SummaryText: summaryText,
                Error: null,
                ExecutedByMachineId: thisMachine?.Value);

            succeeded = true;
            yield return new EngineeringStreamChunk(
                Stage: EngineerPipelineStages.ApprovalGate,
                Progress: summaryText,
                Done: true,
                Result: response);
        }
        finally
        {
            if (!succeeded && lease is not null)
            {
                await CleanupBestEffortAsync(lease).ConfigureAwait(false);
            }
        }
    }

    // The candidate host verifier (MCP + Playwright + OTel against an isolated candidate) when one is configured, else the
    // installation's live verifier.
    private async Task<EngineerLiveReport> VerifyLiveAsync(
        string treePath,
        string goal,
        string[] changedFiles,
        string commitSha,
        string brainId,
        CancellationToken ct)
    {
        var report = candidateHostVerifier is { IsConfigured: true } candidates
            ? await candidates.VerifyCandidateAsync(
                new CandidateLiveVerificationRequest(
                    WorktreePath: treePath,
                    Goal: goal,
                    ChangedFiles: changedFiles,
                    CommitSha: commitSha,
                    TouchesUi: changedFiles.Any(static f =>
                        f.EndsWith(".dart", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase)
                        || f.Contains("Apps/", StringComparison.OrdinalIgnoreCase)
                        || f.Contains("UI/", StringComparison.OrdinalIgnoreCase)),
                    BrainId: brainId,
                    Plan: EngineerLiveVerifier.DeriveVerificationPlan(changedFiles, EngineerLiveVerifier.BrainOf(brainId))),
                ct).ConfigureAwait(false)
            : await liveVerifier!.VerifyLiveAsync(treePath, goal, changedFiles, ct).ConfigureAwait(false);
        return report ?? throw new InvalidOperationException("Live verification returned no report on Paired PC; fail-closed refusal.");
    }

    // The UI state-graph gate checks against the brain's introspector when this PC hosts one.
    private IUiIntrospector? UiIntrospectorFor(string brainId)
    {
        if (proxies is null || string.IsNullOrWhiteSpace(brainId))
        {
            return null;
        }

        try
        {
            return proxies.Get<IUiIntrospector>(IUiIntrospector.NeuronIdOf(new DigitalBrain.BrainId(brainId)));
        }
        catch (InvalidOperationException error)
        {
            _logger.LogSwallowed(error, "optional ui introspector is not hosted on this Paired PC");
            return null;
        }
    }

    private static EngineerTaskSlice[]? TryDeserializeSlices(string? slicesJson)
    {
        if (string.IsNullOrWhiteSpace(slicesJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<EngineerTaskSlice[]>(slicesJson, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ShortSha(string sha)
        => sha.Length > 8 ? sha[..8] : sha;

    private async Task CleanupBestEffortAsync(WorkTreeLease lease)
    {
        try
        {
            using var cleanupCts = new CancellationTokenSource(CleanupTimeout);
            await workTree.CleanupAsync(lease, cleanupCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Best-effort worktree cleanup failed on Paired PC for run '{RunId}'.", lease.RunId);
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogDebug(ex, "Best-effort worktree cleanup timed out on Paired PC for run '{RunId}'.", lease.RunId);
        }
    }

    // Runs one stage and turns what it throws into the error the relay reports: the execution cap becomes "timeout: ...",
    // a caller's cancellation propagates, anything else names the stage that failed.
    private sealed class StageRunner(ILogger logger, string runId, int timeoutSeconds, CancellationTokenSource timeout, CancellationToken callerCt)
    {
        public async Task<(T? Value, string? Error)> RunAsync<T>(string stage, Func<Task<T>> work) where T : class
        {
            try
            {
                return (await work().ConfigureAwait(false), null);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !callerCt.IsCancellationRequested)
            {
                logger.LogWarning("Stage {Stage} timed out on Paired PC for run '{RunId}' after {TimeoutSeconds}s.", stage, runId, timeoutSeconds);
                return (null, string.Create(CultureInfo.InvariantCulture, $"timeout: {stage} exceeded {timeoutSeconds}s execution cap on Paired PC."));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Stage {Stage} failed on Paired PC for run '{RunId}'.", stage, runId);
                return (null, $"{stage} failed on Paired PC: {ex.Message}");
            }
        }
    }
}
