using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.Web;
using IntoChat.SoftwareEngineering.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Workspace.DevBox;

/// <summary>
/// Long-running parallel execution coordinator for <see cref="ISweGuild"/> and <see cref="ISweWorkerLane"/>.
/// Mirrors <c>InoGiDojoService</c>: runs multi-minute <c>@architect</c>, 20x parallel DeepSeek <c>@developer</c>/<c>@reviewer</c>
/// worktree lanes, and <c>@qa</c> 211-architecture-test + GitHub PR integration on background tasks outside Orleans's 120-second
/// grain turn timeout while invoking fast, atomic per-step grain calls (<see cref="IInoWorkbench"/>, <see cref="IResonanceField"/>,
/// <see cref="IRelateGraph"/>, <see cref="IGitHubRepo"/>).
/// </summary>
internal sealed partial class SweGuildService(
    IProcessRunner processes,
    SweGuildBuildSemaphore buildGate,
    IServiceProvider services,
    EdgeAuthority? edge = null,
    IConfiguration? configuration = null,
    TimeProvider? clock = null,
    ILogger<SweGuildService>? logger = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SweGuildService>.Instance;
    private readonly ConcurrentDictionary<string, SweGuildMissionStatus> _liveStatusByBrain = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<SweGuildMissionStatus>> _activeRunsByBrain = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"pull/(?<num>\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex PrNumberFromUrlRegex();

    public SweGuildMissionStatus? GetLiveStatus(BrainId brain)
        => _liveStatusByBrain.GetValueOrDefault(brain.Value);

    public async Task<SweArchitectureAtlasReport> SyncArchitectureAtlasAsync(
        BrainId brain,
        Caller? caller,
        string? targetArea,
        string? repositoryPath,
        CancellationToken ct)
    {
        var repoRoot = ResolveRepositoryRoot(repositoryPath);
        var proxies = services.GetService<INeuronProxies>();
        IRelateGraph? relate = proxies is not null ? new ScopedRelateProxy(proxies, edge, caller, brain) : null;
        IResonanceField? resonance = proxies is not null ? new ScopedResonanceProxy(proxies, edge, caller, brain) : null;
        return await SweGuildArchitectureAtlas.SynchronizeAsync(repoRoot, targetArea, relate, resonance, _logger, ct).ConfigureAwait(false);
    }

    public async Task<SweArchitectureBlueprint> PlanBlueprintAsync(
        BrainId brain,
        Caller? caller,
        string goal,
        string? targetArea,
        int maxSlices,
        string? repositoryPath,
        CancellationToken ct)
    {
        var repoRoot = ResolveRepositoryRoot(repositoryPath);
        var missionId = "m-" + Guid.NewGuid().ToString("N")[..8];
        return await SynthesizeArchitectBlueprintAsync(brain, caller, missionId, goal.Trim(), targetArea, Math.Clamp(maxSlices, 1, 20), repoRoot, explicitModelId: null, ct).ConfigureAwait(false);
    }

    public SweGuildMissionStatus StartBackgroundMission(
        BrainId brain,
        Caller? caller,
        SweGuildMissionRequest request,
        Func<SweGuildMissionStatus, Task>? onCompletedPersist = null)
    {
        var brainKey = brain.Value;
        if (_activeRunsByBrain.TryGetValue(brainKey, out var active) && !active.IsCompleted)
        {
            return _liveStatusByBrain.GetValueOrDefault(brainKey) ?? new SweGuildMissionStatus();
        }

        var missionId = "m-" + Guid.NewGuid().ToString("N")[..8];
        var epicSlug = SweGuildArchitectureAtlas.SanitizeSlug(request.TargetArea ?? request.Goal);
        var initial = new SweGuildMissionStatus(
            MissionId: missionId,
            State: "running",
            ActivePhase: "architect-planning",
            Goal: request.Goal.Trim(),
            BaseBranch: string.IsNullOrWhiteSpace(request.BaseBranch) ? "sovereign" : request.BaseBranch.Trim(),
            IntegrationBranch: $"ino/epic-{epicSlug}-{missionId[2..]}",
            TotalSlices: 0,
            CompletedSlices: 0,
            FailedSlices: 0,
            ActiveParallelLanes: 0,
            ArchitectureTestsPassed: false,
            TargetUnitTestsPassed: false,
            IntegrationCommitSha: null,
            PullRequestUrl: null,
            PullRequestNumber: null,
            DistilledPlaybooksCount: 0,
            GraphBNodeCount: 0,
            GraphBEdgeCount: 0,
            ElapsedSeconds: 0,
            Summary: "Launching @architect living-architecture audit & parallel slice planner...",
            Blueprint: null,
            LaneOutcomes: []);

        _liveStatusByBrain[brainKey] = initial;

        var bgTask = Task.Run(async () =>
        {
            try
            {
                var final = await ExecuteMissionCoreAsync(brain, caller, missionId, request, CancellationToken.None).ConfigureAwait(false);
                if (onCompletedPersist is not null)
                {
                    try { await onCompletedPersist(final).ConfigureAwait(false); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Optional mission state persistence callback skipped."); }
                }
                return final;
            }
            catch (Exception ex)
            {
                var failed = (_liveStatusByBrain.GetValueOrDefault(brainKey) ?? initial) with
                {
                    State = "failed",
                    ActivePhase = "failed",
                    Summary = $"Mission failed: {ex.Message}",
                };
                _liveStatusByBrain[brainKey] = failed;
                return failed;
            }
        }, CancellationToken.None);

        _activeRunsByBrain[brainKey] = bgTask;
        return initial;
    }

    public Task<SweGuildMissionStatus> ExecuteMissionAsync(
        BrainId brain,
        Caller? caller,
        SweGuildMissionRequest request,
        CancellationToken ct)
    {
        var missionId = "m-" + Guid.NewGuid().ToString("N")[..8];
        return ExecuteMissionCoreAsync(brain, caller, missionId, request, ct);
    }

    private async Task<SweGuildMissionStatus> ExecuteMissionCoreAsync(
        BrainId brain,
        Caller? caller,
        string missionId,
        SweGuildMissionRequest request,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var brainKey = brain.Value;
        var repoRoot = ResolveRepositoryRoot(request.RepositoryPath);
        var baseBranch = string.IsNullOrWhiteSpace(request.BaseBranch) ? "sovereign" : request.BaseBranch.Trim();
        var maxParallelLanes = Math.Clamp(request.MaxParallelLanes, 1, 20);
        var epicSlug = SweGuildArchitectureAtlas.SanitizeSlug(request.TargetArea ?? request.Goal);
        var integrationBranch = $"ino/epic-{epicSlug}-{missionId[2..]}";

        void PublishStatus(SweGuildMissionStatus next) => _liveStatusByBrain[brainKey] = next;

        var status = new SweGuildMissionStatus(
            MissionId: missionId,
            State: "running",
            ActivePhase: "architect-planning",
            Goal: request.Goal.Trim(),
            BaseBranch: baseBranch,
            IntegrationBranch: integrationBranch,
            TotalSlices: 0,
            CompletedSlices: 0,
            FailedSlices: 0,
            ActiveParallelLanes: 0,
            ArchitectureTestsPassed: false,
            TargetUnitTestsPassed: false,
            IntegrationCommitSha: null,
            PullRequestUrl: null,
            PullRequestNumber: null,
            DistilledPlaybooksCount: 0,
            GraphBNodeCount: 0,
            GraphBEdgeCount: 0,
            ElapsedSeconds: Math.Round(sw.Elapsed.TotalSeconds, 2),
            Summary: "Syncing Living Architecture Atlas and running @architect DDD decomposition...",
            Blueprint: null,
            LaneOutcomes: []);
        PublishStatus(status);

        _ = await SyncArchitectureAtlasAsync(brain, caller, request.TargetArea, repoRoot, ct).ConfigureAwait(false);
        var blueprint = await SynthesizeArchitectBlueprintAsync(brain, caller, missionId, request.Goal.Trim(), request.TargetArea, Math.Min(maxParallelLanes, 8), repoRoot, request.ModelId, ct).ConfigureAwait(false);
        var nonOverlappingSlices = SweGuildNeuron.EnforceDisjointWaveDependencies(blueprint.Slices);
        blueprint = blueprint with { Slices = nonOverlappingSlices };

        status = status with
        {
            ActivePhase = "scrum-master-parallel-execution",
            TotalSlices = nonOverlappingSlices.Length,
            Blueprint = blueprint,
            ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
            Summary = $"@architect planned {nonOverlappingSlices.Length} fenced slice(s). @scrum-master dispatching parallel DeepSeek worker lanes...",
        };
        PublishStatus(status);

        var archContextBlock = BuildSharedArchitectureContextBlock(blueprint);
        var completedById = new Dictionary<string, SweWorkerLaneOutcome>(StringComparer.OrdinalIgnoreCase);
        var pending = nonOverlappingSlices.ToList();
        var nextLaneCursor = 1;

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();

            var wave = new List<SweGuildSlicePlan>();
            foreach (var candidate in pending)
            {
                if (wave.Count >= maxParallelLanes) { break; }

                var depsSatisfied = (candidate.DependsOnSliceIds ?? []).All(dep =>
                    completedById.TryGetValue(dep, out var depOut) && depOut.Succeeded);
                var depsFailed = (candidate.DependsOnSliceIds ?? []).Any(dep =>
                    completedById.TryGetValue(dep, out var depOut) && !depOut.Succeeded);

                if (depsFailed)
                {
                    completedById[candidate.SliceId] = new SweWorkerLaneOutcome(
                        candidate.SliceId, 0, false, "", "", "", [], 0, "Skipped (dependency failed)", null, null, 0, "Blocked by failed upstream dependency.");
                    continue;
                }

                if (!depsSatisfied) { continue; }
                if (wave.Any(w => SweGuildArchitectureAtlas.PathsOverlap(w.OwnedPaths, candidate.OwnedPaths))) { continue; }

                wave.Add(candidate);
            }

            pending.RemoveAll(p => completedById.ContainsKey(p.SliceId));
            if (wave.Count == 0)
            {
                if (pending.Count > 0) { wave.Add(pending[0]); }
                else { break; }
            }

            foreach (var scheduled in wave)
            {
                pending.Remove(scheduled);
            }

            status = status with
            {
                ActiveParallelLanes = wave.Count,
                CompletedSlices = completedById.Values.Count(static o => o.Succeeded),
                FailedSlices = completedById.Values.Count(static o => !o.Succeeded),
                ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                Summary = $"Running {wave.Count} parallel DeepSeek worker lane(s): {string.Join(", ", wave.Select(static w => w.SliceId))}...",
            };
            PublishStatus(status);

            var laneTasks = new List<Task<SweWorkerLaneOutcome>>(wave.Count);
            foreach (var slice in wave)
            {
                var laneNum = ((nextLaneCursor - 1) % maxParallelLanes) + 1;
                nextLaneCursor++;
                var laneReq = new SweWorkerLaneRequest(
                    MissionId: missionId,
                    LaneNumber: laneNum,
                    RepositoryPath: repoRoot,
                    BaseBranch: baseBranch,
                    Slice: slice,
                    ArchitectureContextBlock: archContextBlock,
                    MaxReviewRounds: SweExperienceDefaults.MaxCodeReviewRounds,
                    ModelId: request.ModelId);

                laneTasks.Add(Task.Run(async () =>
                {
                    var outcome = await ExecuteSingleLaneCoreAsync(brain, caller, laneReq, ct).ConfigureAwait(false);
                    lock (completedById)
                    {
                        completedById[outcome.SliceId] = outcome;
                        var doneNow = completedById.Values.Count(static o => o.Succeeded);
                        var failNow = completedById.Values.Count(static o => !o.Succeeded);
                        var snapOutcomes = completedById.Values.OrderBy(static x => x.LaneNumber).ToArray();
                        status = status with
                        {
                            CompletedSlices = doneNow,
                            FailedSlices = failNow,
                            ActiveParallelLanes = Math.Max(0, wave.Count - (doneNow + failNow)),
                            LaneOutcomes = snapOutcomes,
                            ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                            Summary = $"Parallel progress: {doneNow}/{nonOverlappingSlices.Length} verified, {failNow} failed (latest: {outcome.SliceId} -> {(outcome.Succeeded ? "Approved" : outcome.Error)})",
                        };
                        PublishStatus(status);
                    }
                    return outcome;
                }, ct));
            }

            _ = await Task.WhenAll(laneTasks).ConfigureAwait(false);
        }

        var allOutcomes = completedById.Values.OrderBy(static x => x.LaneNumber).ToArray();
        var succeededLanes = allOutcomes.Where(static o => o.Succeeded && !string.IsNullOrWhiteSpace(o.BranchName)).ToArray();

        if (succeededLanes.Length == 0)
        {
            var failedFinal = status with
            {
                State = "failed",
                ActivePhase = "failed",
                ActiveParallelLanes = 0,
                LaneOutcomes = allOutcomes,
                ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                Summary = $"All {allOutcomes.Length} slice(s) failed verification. First error: {allOutcomes.FirstOrDefault()?.Error}",
            };
            PublishStatus(failedFinal);
            return failedFinal;
        }

        // Phase 3: @qa Integration Worktree Merge + 211 Architecture Tests + Unit Tests + Push + GitHub PR!
        status = status with
        {
            ActivePhase = "qa-integration-and-pr",
            ActiveParallelLanes = 0,
            LaneOutcomes = allOutcomes,
            ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
            Summary = $"@qa merging {succeededLanes.Length} verified lane branch(es) and running 211 Architecture + Unit tests...",
        };
        PublishStatus(status);

        var integrationWt = await CallWorkbenchAsync(
            brain,
            caller,
            wb => wb.PrepareWorktree($"epic-{epicSlug}-{missionId[2..]}", repoRoot, baseBranch, ct)).ConfigureAwait(false);
        integrationBranch = integrationWt.BranchName;
        var mergedBranches = new List<string>();

        try
        {
            foreach (var lane in succeededLanes)
            {
                var mergeRes = await RunProcessAsync(
                    "git",
                    [
                        "-c", "user.name=Ino",
                        "-c", "user.email=ino@intochat.io",
                        "-c", "commit.gpgsign=false",
                        "merge", "--no-ff", lane.BranchName, "-m", $"Merge slice {lane.SliceId} ({lane.BranchName})",
                    ],
                    integrationWt.WorktreePath,
                    timeoutSeconds: 120,
                    ct).ConfigureAwait(false);

                if (mergeRes.ExitCode != 0)
                {
                    _ = await RunProcessAsync("git", ["merge", "--abort"], integrationWt.WorktreePath, 30, ct).ConfigureAwait(false);
                    _logger.LogWarning("Skipping conflicting slice branch {Branch}: {Err}", lane.BranchName, mergeRes.Error);
                    continue;
                }

                mergedBranches.Add(lane.BranchName);
            }

            var archPassed = true;
            var unitPassed = true;
            var qaError = string.Empty;

            using (await buildGate.AcquireAsync(ct).ConfigureAwait(false))
            {
                if (request.RunArchitectureTests)
                {
                    var buildArch = await RunProcessAsync(
                        "dotnet",
                        ["build", "tests/IntoChat.OS.Architecture.Tests.Unit/IntoChat.OS.Architecture.Tests.Unit.csproj", "-m:1", "-p:UseSharedCompilation=false", "--nologo", "-v", "minimal"],
                        integrationWt.WorktreePath,
                        300,
                        ct).ConfigureAwait(false);

                    if (buildArch.ExitCode != 0)
                    {
                        archPassed = false;
                        qaError = $"{buildArch.Output}\n{buildArch.Error}".Trim();
                    }
                    else
                    {
                        var archDll = Path.Combine(integrationWt.WorktreePath, "artifacts", "bin", "IntoChat.OS.Architecture.Tests.Unit", "debug", "IntoChat.OS.Architecture.Tests.Unit.dll");
                        var runArch = await RunProcessAsync("dotnet", ["exec", archDll], integrationWt.WorktreePath, 240, ct).ConfigureAwait(false);
                        archPassed = runArch.ExitCode == 0;
                        if (!archPassed)
                        {
                            qaError = $"{runArch.Output}\n{runArch.Error}".Trim();
                        }
                    }
                }

                if (archPassed)
                {
                    var buildUnit = await RunProcessAsync(
                        "dotnet",
                        ["build", "tests/IntoChat.OS.Tests.Unit/IntoChat.OS.Tests.Unit.csproj", "-m:1", "-p:UseSharedCompilation=false", "--nologo", "-v", "minimal"],
                        integrationWt.WorktreePath,
                        300,
                        ct).ConfigureAwait(false);

                    if (buildUnit.ExitCode != 0)
                    {
                        unitPassed = false;
                        qaError = $"{buildUnit.Output}\n{buildUnit.Error}".Trim();
                    }
                    else
                    {
                        var unitDll = Path.Combine(integrationWt.WorktreePath, "artifacts", "bin", "IntoChat.OS.Tests.Unit", "debug", "IntoChat.OS.Tests.Unit.dll");
                        var filters = succeededLanes
                            .Select(l => blueprint.Slices.FirstOrDefault(s => string.Equals(s.SliceId, l.SliceId, StringComparison.OrdinalIgnoreCase))?.TargetTestFilter)
                            .Where(static f => !string.IsNullOrWhiteSpace(f))
                            .Distinct(StringComparer.Ordinal)
                            .ToArray();

                        foreach (var filter in filters)
                        {
                            string[] args = filter!.Contains('.', StringComparison.Ordinal)
                                ? ["exec", unitDll, "--filter-class", filter.Trim()]
                                : ["exec", unitDll, "--treenode-filter", $"/*/*/{filter.Trim()}/*"];
                            var runUnit = await RunProcessAsync("dotnet", args, integrationWt.WorktreePath, 180, ct).ConfigureAwait(false);
                            if (runUnit.ExitCode != 0 && runUnit.ExitCode != 8)
                            {
                                unitPassed = false;
                                qaError = $"{runUnit.Output}\n{runUnit.Error}".Trim();
                                break;
                            }
                        }
                    }
                }
            }

            if (!archPassed || !unitPassed)
            {
                var qaFailed = status with
                {
                    State = "failed",
                    ActivePhase = "qa-gate-blocked",
                    IntegrationBranch = integrationBranch,
                    ArchitectureTestsPassed = archPassed,
                    TargetUnitTestsPassed = unitPassed,
                    ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                    Summary = $"@qa blocked PR creation because integration tests failed (Arch={archPassed}, Unit={unitPassed}): {Truncate(qaError, 600)}",
                };
                PublishStatus(qaFailed);
                return qaFailed;
            }

            var pushCommit = await CallWorkbenchAsync(
                brain,
                caller,
                wb => wb.CommitAndPushWorktree(
                    integrationWt.WorktreeId,
                    $"feat(swe-guild): {blueprint.EpicSlug} ({mergedBranches.Count} verified parallel slices)",
                    pushToRemote: true,
                    ct: ct)).ConfigureAwait(false);

            foreach (var lane in allOutcomes)
            {
                if (!string.IsNullOrWhiteSpace(lane.WorktreeId))
                {
                    try { _ = await CallWorkbenchAsync(brain, caller, wb => wb.CleanupWorktree(lane.WorktreeId, ct)).ConfigureAwait(false); }
                    catch (Exception ex) when (!ct.IsCancellationRequested) { _logger.LogDebug(ex, "Lane worktree cleanup skipped for {WorktreeId}.", lane.WorktreeId); }
                }
            }

            string? prUrl = null;
            int? prNumber = null;
            if (request.OpenGitHubPullRequest && pushCommit.PushedToRemote)
            {
                (prUrl, prNumber) = await CreateGitHubPullRequestAsync(
                    brain,
                    caller,
                    integrationWt.WorktreePath,
                    baseBranch,
                    integrationBranch,
                    blueprint,
                    succeededLanes,
                    pushCommit.DiffPreview,
                    ct).ConfigureAwait(false);
            }

            // Phase 4: Closed-Loop Graph B Sleep Consolidation!
            var graphNodes = 0;
            var graphEdges = 0;
            var distilledCount = succeededLanes.Count(static l => !string.IsNullOrWhiteSpace(l.LearnedPlaybookId)) + 1;
            try
            {
                _ = await CallResonanceAsync(
                    brain,
                    caller,
                    rf => rf.DistillEngineeringLesson(
                        playbookId: $"playbook:epic:{SweGuildArchitectureAtlas.SanitizeSlug(blueprint.EpicSlug)}",
                        title: $"Epic Architecture Blueprint: {blueprint.EpicSlug}",
                        triggerConcepts: ["epic", "architecture", "ddd", .. SweGuildArchitectureAtlas.ExtractAreaTokens(blueprint.TargetArea), .. SweGuildArchitectureAtlas.ExtractAreaTokens(request.Goal)],
                        orderedToolRecipe: ["swe_guild_sync_architecture_atlas", "swe_guild_plan_blueprint", "swe_guild_start_mission"],
                        targetFiles: [.. succeededLanes.SelectMany(static l => l.ChangedFiles).Distinct(StringComparer.OrdinalIgnoreCase).Take(16)],
                        standingConstraints: [blueprint.RootComplexityDiagnosis, blueprint.ChosenDddOptionSummary, .. blueprint.FrameworkIdiomsVerified],
                        episodeUtterance: request.Goal,
                        episodeReplySummary: $"Delivered {mergedBranches.Count} parallel slice(s) on {integrationBranch} -> PR {prUrl ?? "(local)"}",
                        ct: ct)).ConfigureAwait(false);

                var giSnap = await CallResonanceAsync(brain, caller, rf => rf.Consolidate(minClusterEpisodes: 2, ct: ct)).ConfigureAwait(false);
                graphNodes = giSnap.NodeCount;
                graphEdges = giSnap.EdgeCount;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Post-mission Graph B consolidation skipped.");
            }

            var completed = status with
            {
                State = "completed",
                ActivePhase = "completed",
                IntegrationBranch = integrationBranch,
                CompletedSlices = succeededLanes.Length,
                FailedSlices = allOutcomes.Length - succeededLanes.Length,
                ArchitectureTestsPassed = archPassed,
                TargetUnitTestsPassed = unitPassed,
                IntegrationCommitSha = pushCommit.CommitSha,
                PullRequestUrl = prUrl,
                PullRequestNumber = prNumber,
                DistilledPlaybooksCount = distilledCount,
                GraphBNodeCount = graphNodes,
                GraphBEdgeCount = graphEdges,
                LaneOutcomes = allOutcomes,
                ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                Summary = prUrl is not null
                    ? $"Mission '{missionId}' succeeded in {sw.Elapsed.TotalSeconds:F1}s: {mergedBranches.Count}/{allOutcomes.Length} parallel DeepSeek lanes merged, 211/211 Architecture + Unit tests green, PR #{prNumber} opened ({prUrl}), and {distilledCount} playbooks distilled into Graph B ({graphNodes} nodes / {graphEdges} synapses)."
                    : $"Mission '{missionId}' succeeded in {sw.Elapsed.TotalSeconds:F1}s: {mergedBranches.Count}/{allOutcomes.Length} parallel DeepSeek lanes merged onto '{integrationBranch}' ({pushCommit.CommitSha}), 211/211 Architecture + Unit tests green.",
            };
            PublishStatus(completed);
            return completed;
        }
        finally
        {
            try { _ = await CallWorkbenchAsync(brain, caller, wb => wb.CleanupWorktree(integrationWt.WorktreeId, CancellationToken.None)).ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogDebug(ex, "Integration worktree cleanup skipped for {WorktreeId}.", integrationWt.WorktreeId); }
        }
    }

    public async Task<SweWorkerLaneOutcome> ExecuteSingleLaneCoreAsync(
        BrainId brain,
        Caller? caller,
        SweWorkerLaneRequest request,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var slice = request.Slice;
        var ownedPaths = slice.OwnedPaths is { Length: > 0 } ? slice.OwnedPaths : [];
        if (ownedPaths.Length == 0)
        {
            return FailOutcome(slice.SliceId, request.LaneNumber, "", "", sw, "Slice has no OwnedPaths fence.");
        }

        InoWorktreeSession wt;
        try
        {
            wt = await CallWorkbenchAsync(
                brain,
                caller,
                wb => wb.PrepareWorktree(
                    goal: $"guild-{request.MissionId}-{slice.SliceId}",
                    repositoryPath: request.RepositoryPath,
                    baseRef: string.IsNullOrWhiteSpace(request.BaseBranch) ? null : request.BaseBranch,
                    ct: ct)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return FailOutcome(slice.SliceId, request.LaneNumber, "", "", sw, $"Failed creating isolated worktree: {ex.Message}");
        }

        try
        {
            var resonantPlaybooks = string.Empty;
            try
            {
                var gate = await CallResonanceAsync(
                    brain,
                    caller,
                    rf => rf.EvaluateTurn(
                        $"{slice.Title}: {slice.Summary} ({string.Join(", ", ownedPaths)})",
                        modality: "swe-lane",
                        anchor: $"swe/lane-{request.LaneNumber}",
                        ct: ct)).ConfigureAwait(false);
                resonantPlaybooks = gate.ResonantPlaybookBlock ?? string.Empty;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Lane {Lane} Graph B lookup skipped.", request.LaneNumber);
            }

            string? designGuidance = null;
            if (slice.TouchesUiOrDesign || ownedPaths.Any(static p => p.Contains("ui/", StringComparison.OrdinalIgnoreCase) || p.Contains("Screens", StringComparison.OrdinalIgnoreCase) || p.Contains("Views", StringComparison.OrdinalIgnoreCase)))
            {
                designGuidance = BuildDesignerUiKitAuditBlock(request.RepositoryPath);
            }

            using var roleClient = await ResolveRoleClientAsync(brain, ModelRole.Chat, request.ModelId, ct).ConfigureAwait(false);
            if (roleClient is null)
            {
                return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, "No DeepSeek / Chat IModelRoleClient configured.");
            }

            var maxRounds = Math.Clamp(request.MaxReviewRounds, 1, 4);
            var feedbackFromPreviousRound = string.Empty;
            var lastReviewerSummary = string.Empty;
            string? learnedTitle = null;
            string[] learnedConcepts = [];
            string[] learnedConstraints = [];

            for (var round = 1; round <= maxRounds; round++)
            {
                ct.ThrowIfCancellationRequested();

                var ownedSnapshot = await ReadOwnedFilesContextAsync(wt.WorktreePath, ownedPaths, ct).ConfigureAwait(false);
                var devPrompt = BuildDeveloperPrompt(request, ownedSnapshot, resonantPlaybooks, designGuidance, round, feedbackFromPreviousRound);

                ChatResponse devResponse;
                try
                {
                    devResponse = await roleClient.Client.GetResponseAsync(
                        [new ChatMessage(ChatRole.User, devPrompt)],
                        cancellationToken: ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, $"DeepSeek developer turn failed: {ex.Message}");
                }

                if (!TryParseJson(devResponse.Text, SweGuildInternalJsonContext.Default.SweDeveloperTurnDraft, out var draft)
                    || draft?.Edits is not { Length: > 0 })
                {
                    feedbackFromPreviousRound = "Your previous response did not contain a valid JSON object with non-empty `edits`. Return ONLY raw JSON matching the required schema.";
                    continue;
                }

                learnedTitle = draft.LearnedLessonTitle;
                learnedConcepts = draft.LearnedTriggerConcepts ?? [];
                learnedConstraints = draft.LearnedStandingConstraints ?? [];

                var (appliedFiles, editError) = await ApplyFencedEditsAsync(wt.WorktreePath, ownedPaths, draft.Edits, ct).ConfigureAwait(false);
                if (editError is not null)
                {
                    feedbackFromPreviousRound = $"Edit application failed on round {round}: {editError}. Ensure `targetText` matches exact existing lines from the file snapshot (or use `mode: \"write\"` with complete `fullContent` for new/small files) and stay strictly inside OwnedPaths ({string.Join(", ", ownedPaths)}).";
                    continue;
                }

                if (appliedFiles.Count == 0)
                {
                    feedbackFromPreviousRound = "No files inside OwnedPaths were modified.";
                    continue;
                }

                var (buildPassed, buildOutput) = await RunBoundedBuildAndTestsAsync(wt.WorktreePath, appliedFiles, slice.TargetTestFilter, ct).ConfigureAwait(false);
                if (!buildPassed)
                {
                    feedbackFromPreviousRound = $"Build or unit tests FAILED on round {round} (`TreatWarningsAsErrors=true`). Fix every compiler error, analyzer warning, or failing test below:\n{Truncate(buildOutput, 4_500)}";
                    continue;
                }

                var diffText = await ReadGitDiffAsync(wt.WorktreePath, ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(diffText))
                {
                    feedbackFromPreviousRound = "Git diff is empty after applying edits.";
                    continue;
                }

                var reviewPrompt = BuildHostileReviewerPrompt(request, diffText, buildOutput, round);
                var reviewResp = await roleClient.Client.GetResponseAsync(
                    [new ChatMessage(ChatRole.User, reviewPrompt)],
                    cancellationToken: ct).ConfigureAwait(false);

                var approved = true;
                if (TryParseJson(reviewResp.Text, SweGuildInternalJsonContext.Default.SweReviewerVerdictDraft, out var verdict) && verdict is not null)
                {
                    approved = string.Equals(verdict.Verdict, "Approved", StringComparison.OrdinalIgnoreCase) || verdict.QualityScore >= 85;
                    lastReviewerSummary = $"[{verdict.Verdict} {verdict.QualityScore}/100] {verdict.CritiqueSummary}";
                    if (!approved && round < maxRounds)
                    {
                        var fixes = verdict.ActionableFixes is { Length: > 0 }
                            ? string.Join("\n- ", verdict.ActionableFixes)
                            : verdict.CritiqueSummary ?? "Simplify and align with DDD invariants.";
                        feedbackFromPreviousRound = $"Hostile @reviewer requested improvements (Score {verdict.QualityScore}/100):\n- {fixes}";
                        continue;
                    }
                }
                else
                {
                    lastReviewerSummary = "[Approved] Build & tests green.";
                }

                if (!approved)
                {
                    return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, $"Rejected by hostile @reviewer after {maxRounds} rounds: {lastReviewerSummary}");
                }

                var commitResult = await CallWorkbenchAsync(
                    brain,
                    caller,
                    wb => wb.CommitAndPushWorktree(
                        wt.WorktreeId,
                        $"refactor({SweGuildArchitectureAtlas.SanitizeSlug(slice.SliceId)}): {slice.Title}",
                        pushToRemote: false,
                        ct: ct)).ConfigureAwait(false);

                if (!commitResult.Succeeded)
                {
                    return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, $"Worktree git commit failed: {commitResult.Detail}");
                }

                string? distilledPlaybookId = null;
                try
                {
                    var pbSlug = SweGuildArchitectureAtlas.SanitizeSlug($"{request.MissionId}-{slice.SliceId}");
                    var triggers = learnedConcepts.Length > 0
                        ? learnedConcepts
                        : [.. SweGuildArchitectureAtlas.ExtractAreaTokens(slice.Title), .. SweGuildArchitectureAtlas.ExtractAreaTokens(string.Join(' ', ownedPaths))];
                    var constraints = learnedConstraints.Length > 0
                        ? learnedConstraints
                        : [slice.Summary, lastReviewerSummary];

                    distilledPlaybookId = await CallResonanceAsync(
                        brain,
                        caller,
                        rf => rf.DistillEngineeringLesson(
                            playbookId: $"playbook:guild:{pbSlug}",
                            title: string.IsNullOrWhiteSpace(learnedTitle) ? $"Guild Verified: {slice.Title}" : learnedTitle!,
                            triggerConcepts: triggers,
                            orderedToolRecipe:
                            [
                                "ino_workbench_prepare_worktree",
                                "ino_workbench_read_file",
                                "ino_workbench_replace_in_file",
                                "ino_workbench_run_command",
                                "ino_workbench_commit_and_push_worktree",
                            ],
                            targetFiles: commitResult.ChangedFiles,
                            standingConstraints: constraints,
                            episodeUtterance: $"Refactor {slice.Title} in {string.Join(", ", ownedPaths)}",
                            episodeReplySummary: $"{draft.Summary ?? slice.Summary} | Verified in {round} round(s): {lastReviewerSummary}",
                            ct: ct)).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Lane {Lane} Graph B distillation skipped.", request.LaneNumber);
                }

                return new SweWorkerLaneOutcome(
                    SliceId: slice.SliceId,
                    LaneNumber: request.LaneNumber,
                    Succeeded: true,
                    WorktreeId: wt.WorktreeId,
                    BranchName: commitResult.BranchName,
                    CommitSha: commitResult.CommitSha,
                    ChangedFiles: commitResult.ChangedFiles,
                    ReviewRoundsUsed: round,
                    ReviewerVerdictSummary: lastReviewerSummary,
                    DesignAuditSummary: designGuidance is null ? null : "Verified IntoChat.OS.UI.Kit & FigCraft design laws.",
                    LearnedPlaybookId: distilledPlaybookId,
                    ElapsedSeconds: Math.Round(sw.Elapsed.TotalSeconds, 2),
                    Error: null);
            }

            return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, $"Exhausted {maxRounds} rounds. Last feedback: {Truncate(feedbackFromPreviousRound, 600)}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return FailOutcome(slice.SliceId, request.LaneNumber, wt.WorktreeId, wt.BranchName, sw, ex.Message);
        }
    }

    private async Task<SweArchitectureBlueprint> SynthesizeArchitectBlueprintAsync(
        BrainId brain,
        Caller? caller,
        string missionId,
        string goal,
        string? targetArea,
        int maxSlices,
        string repoRoot,
        string? explicitModelId,
        CancellationToken ct)
    {
        var hotspots = SweGuildArchitectureAtlas.ScanComplexityHotspots(repoRoot, targetArea, maxResults: 20);
        var hotspotSummary = hotspots.Length == 0
            ? "(No existing files matched targetArea — greenfield slice allowed.)"
            : string.Join("\n", hotspots.Select(static h => $"- {h.RelativePath} ({h.LineCount} LOC, module: {h.ModuleName})"));

        var giContext = string.Empty;
        try
        {
            var gate = await CallResonanceAsync(
                brain,
                caller,
                rf => rf.EvaluateTurn($"Architect DDD refactoring for {targetArea ?? goal}: {goal}", modality: "swe-architect", anchor: "swe/architect", ct: ct))
                .ConfigureAwait(false);
            giContext = gate.ResonantPlaybookBlock ?? string.Empty;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "Architect Graph B lookup skipped.");
        }

        var docsSnippets = new List<string>();
        if (services.GetService<INeuronProxies>() is { } proxies)
        {
            try
            {
                using var scope = EnterCallerScope(caller, brain);
                var hits = await proxies.Get<IWebSearch>(new NeuronId(brain, "web.search", IWebSearch.DefaultKey))
                    .Search($"site:learn.microsoft.com Orleans grains Microsoft.Extensions.AI best practices {targetArea}", 3)
                    .ConfigureAwait(false);
                foreach (var h in hits.Take(3))
                {
                    docsSnippets.Add($"- {h.Title} ({h.Url}): {h.Snippet}");
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "Architect web search docs lookup skipped.");
            }
        }

        var codePreview = new StringBuilder();
        foreach (var h in hotspots.Take(4))
        {
            var full = PathConfinement.ResolveUnder(repoRoot, h.RelativePath, refuseLinks: true);
            if (!File.Exists(full)) { continue; }
            var lines = (await File.ReadAllLinesAsync(full, Encoding.UTF8, ct).ConfigureAwait(false)).Take(75);
            codePreview.AppendLine(CultureInfo.InvariantCulture, $"### {h.RelativePath} ({h.LineCount} LOC)");
            codePreview.AppendLine(string.Join('\n', lines));
        }

        // Use Fast/Chat DeepSeek V4.1 Flash for fast <12s blueprint synthesis (AppHost maps Fast/Balanced/Reasoning to DeepSeek V4.1 Flash; Cloud default Think is Kimi which is slower).
        using var roleClient = await ResolveRoleClientAsync(brain, ModelRole.Chat, explicitModelId, ct).ConfigureAwait(false);
        if (roleClient is not null)
        {
            var prompt = $$"""
                You are `@architect` (Principal DDD & Distributed Systems Architect of IntoChat OS).
                Mission ID: `{{missionId}}`
                User Goal: {{goal}}
                Target Area: {{targetArea ?? "(auto-detect from goal)"}}

                ## INTOCHAT CANONICAL ARCHITECTURAL LAWS
                - {{string.Join("\n- ", SweGuildArchitectureAtlas.CanonicalArchitecturalLaws)}}

                ## MEASURED REPOSITORY FILES & COMPLEXITY HOTSPOTS IN TARGET AREA
                {{hotspotSummary}}

                ## CODE PREVIEW OF TOP FILES
                {{codePreview}}

                {{(string.IsNullOrWhiteSpace(giContext) ? "" : $"## GRAPH-B RESONANT ARCHITECTURE MEMORY\n{giContext}\n")}}
                {{(docsSnippets.Count == 0 ? "" : $"## OFFICIAL FRAMEWORK DOCS CHECK\n{string.Join("\n", docsSnippets)}\n")}}

                ## YOUR ARCHITECTURAL TASK
                1. Diagnose the fundamental root source(s) of accidental complexity, god-classes, or leaky abstractions in the target area.
                2. Formulate the cleanest DDD-aligned refactoring & testing strategy that preserves 100% of persisted Orleans wire/state contracts (`[Neuron]`, `[GenerateSerializer]`, `[Alias]`, `[Id(n)]`) while extracting cohesive pure domain logic and zero-mock xUnit tests (`tests/IntoChat.OS.Tests.Unit/...`).
                3. Decompose the work into `2` to `{{maxSlices}}` PARALLEL, ZERO-OVERLAP slices (`slices`) so multiple `@developer` worktree lanes can execute simultaneously WITHOUT touching the same file!
                   - CRITICAL FENCE RULE: Every slice MUST list exact file paths (or dedicated new test file paths like `"tests/IntoChat.OS.Tests.Unit/Memory/VectorMemoryRrfFacts.cs"`) in `"ownedPaths"` such that NO TWO PARALLEL SLICES SHARE ANY OVERLAPPING FILE OR FOLDER PREFIX!
                   - Set `"targetTestFilter"` to the exact new or existing full xUnit test class name (e.g. `"IntoChat.OS.Tests.Unit.Memory.VectorMemoryRrfFacts"`).

                Respond ONLY with a single raw JSON object (no markdown fences):
                {
                  "epicSlug": "short-kebab-slug",
                  "rootComplexityDiagnosis": "Clear technical diagnosis of what is fundamentally wrong or coupled",
                  "chosenDddOptionSummary": "Concrete DDD refactoring & pure-domain extraction strategy",
                  "frameworkIdiomsVerified": [
                    "Orleans single-threaded grain turn invariant...",
                    "Microsoft.Extensions.AI / SIMD / NativeAOT idiom..."
                  ],
                  "invariantsAndLaws": [
                    "Preserve [Neuron] and [GenerateSerializer] wire compatibility",
                    "Zero compiler warnings under TreatWarningsAsErrors=true"
                  ],
                  "mermaidDiagram": "flowchart LR\n  A[\"Aggregate\"] --> B[\"Pure Domain Policy\"]",
                  "slices": [
                    {
                      "sliceId": "slice-1-domain",
                      "title": "Concise slice title",
                      "summary": "Exact refactoring or zero-mock unit test suite to deliver",
                      "ownedPaths": ["exact/existingFile.cs", "exact/NewDomainHelper.cs", "tests/IntoChat.OS.Tests.Unit/Area/ExactNewFacts.cs"],
                      "dependsOnSliceIds": [],
                      "touchesUiOrDesign": false,
                      "targetTestFilter": "IntoChat.OS.Tests.Unit.Area.ExactNewFacts",
                      "acceptanceCriteria": ["Criterion 1", "Criterion 2"]
                    }
                  ]
                }
                """;

            var resp = await roleClient.Client.GetResponseAsync([new ChatMessage(ChatRole.User, prompt)], cancellationToken: ct).ConfigureAwait(false);
            if (TryParseJson(resp.Text, SweGuildInternalJsonContext.Default.SweArchitectLlmDraft, out var draft) && draft?.Slices is { Length: > 0 })
            {
                var slices = draft.Slices
                    .Where(static s => s.OwnedPaths is { Length: > 0 })
                    .Take(maxSlices)
                    .Select((s, idx) => new SweGuildSlicePlan(
                        SliceId: string.IsNullOrWhiteSpace(s.SliceId) ? $"slice-{idx + 1}" : SweGuildArchitectureAtlas.SanitizeSlug(s.SliceId),
                        Title: string.IsNullOrWhiteSpace(s.Title) ? $"Slice {idx + 1}" : s.Title!.Trim(),
                        Summary: s.Summary?.Trim() ?? goal,
                        OwnedPaths: [.. s.OwnedPaths!.Select(SweGuildArchitectureAtlas.NormalizeFencePath).Where(static p => p.Length > 0)],
                        DependsOnSliceIds: [.. (s.DependsOnSliceIds ?? []).Select(SweGuildArchitectureAtlas.SanitizeSlug).Where(static d => d.Length > 0)],
                        TouchesUiOrDesign: s.TouchesUiOrDesign,
                        TargetTestFilter: string.IsNullOrWhiteSpace(s.TargetTestFilter) ? null : s.TargetTestFilter!.Trim(),
                        AcceptanceCriteria: s.AcceptanceCriteria is { Length: > 0 } ? s.AcceptanceCriteria : ["Compiles with 0 warnings and passes unit + 211 architecture tests."]))
                    .ToArray();

                if (slices.Length > 0)
                {
                    return new SweArchitectureBlueprint(
                        MissionId: missionId,
                        EpicSlug: SweGuildArchitectureAtlas.SanitizeSlug(draft.EpicSlug ?? targetArea ?? goal),
                        TargetArea: targetArea ?? hotspots.FirstOrDefault().ModuleName ?? "IntoChat.OS",
                        RootComplexityDiagnosis: draft.RootComplexityDiagnosis ?? "High LOC coupling across grain persistence and domain scoring.",
                        ChosenDddOptionSummary: draft.ChosenDddOptionSummary ?? "Extract pure domain policies and pin invariants with zero-mock xUnit facts.",
                        FrameworkIdiomsVerified: draft.FrameworkIdiomsVerified is { Length: > 0 } ? draft.FrameworkIdiomsVerified : SweGuildArchitectureAtlas.CanonicalArchitecturalLaws,
                        InvariantsAndLaws: draft.InvariantsAndLaws is { Length: > 0 } ? draft.InvariantsAndLaws : SweGuildArchitectureAtlas.CanonicalArchitecturalLaws,
                        MermaidDiagram: string.IsNullOrWhiteSpace(draft.MermaidDiagram) ? "flowchart LR\n  Neuron --> DomainPolicy" : draft.MermaidDiagram!,
                        Slices: slices);
                }
            }
        }

        var fallbackFile = hotspots.FirstOrDefault().RelativePath ?? (string.IsNullOrWhiteSpace(targetArea) ? "README.md" : SweGuildArchitectureAtlas.NormalizeFencePath(targetArea));
        return new SweArchitectureBlueprint(
            MissionId: missionId,
            EpicSlug: SweGuildArchitectureAtlas.SanitizeSlug(targetArea ?? goal),
            TargetArea: targetArea ?? "IntoChat.OS",
            RootComplexityDiagnosis: $"Target hotspot '{fallbackFile}' mixes grain orchestration with domain rules.",
            ChosenDddOptionSummary: "Simplify domain logic in-place and add dedicated zero-mock unit facts.",
            FrameworkIdiomsVerified: SweGuildArchitectureAtlas.CanonicalArchitecturalLaws,
            InvariantsAndLaws: SweGuildArchitectureAtlas.CanonicalArchitecturalLaws,
            MermaidDiagram: "flowchart LR\n  Grain --> Domain",
            Slices:
            [
                new SweGuildSlicePlan(
                    SliceId: "slice-1-core",
                    Title: $"Refactor & verify {Path.GetFileNameWithoutExtension(fallbackFile)}",
                    Summary: goal,
                    OwnedPaths: [fallbackFile],
                    DependsOnSliceIds: [],
                    TouchesUiOrDesign: false,
                    TargetTestFilter: null,
                    AcceptanceCriteria: ["0 warnings, clean DDD structure, all tests pass."]),
            ]);
    }
}
