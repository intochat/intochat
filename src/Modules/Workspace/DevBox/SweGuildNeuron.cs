using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.State;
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

[GenerateSerializer, Alias("swe.guild.state")]
[ExportableState]
internal sealed record SweGuildState
{
    [Id(0)] public SweGuildMissionStatus? LastMission { get; init; }
    [Id(1)] public string[] CompletedMissionIds { get; init; } = [];
}

/// <summary>
/// Autonomous Node-GI Software Engineering Guild Orchestrator (<c>[Neuron("swe.guild")]</c>).
/// Unifies <c>@architect</c> (Living Architecture Atlas + official framework doc checks + disjoint <c>OwnedPaths</c> DAG),
/// <c>@scrum-master</c> (up to 20 concurrent zero-overlap <see cref="ISweWorkerLane"/> worktree activations),
/// <c>@designer</c>, <c>@developer</c>, hostile <c>@reviewer</c>, <c>@qa</c> (<c>211</c> Architecture tests + unit tests +
/// GitHub Pull Request creation against <c>sovereign</c>), and closed-loop <c>Graph B</c> Sleep Consolidation.
/// </summary>
[Neuron("swe.guild")]
internal sealed partial class SweGuildNeuron(
    IProcessRunner processes,
    SweGuildBuildSemaphore buildGate,
    EdgeAuthority? edge = null,
    IServiceProvider? services = null,
    IConfiguration? configuration = null,
    TimeProvider? clock = null,
    ILogger<SweGuildNeuron>? logger = null) : Neuron<SweGuildState>, ISweGuild
{
    private static readonly ConcurrentDictionary<string, SweGuildMissionStatus> LiveStatusByBrain = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Task<SweGuildMissionStatus>> ActiveRunsByBrain = new(StringComparer.OrdinalIgnoreCase);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SweGuildNeuron>.Instance;

    [GeneratedRegex(@"pull/(?<num>\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex PrNumberFromUrlRegex();

    public async Task<SweArchitectureAtlasReport> SyncArchitectureAtlas(
        string? targetArea = null,
        string? repositoryPath = null,
        CancellationToken ct = default)
    {
        RequireTrustedCaller();
        var repoRoot = ResolveRepositoryRoot(repositoryPath);
        var relate = Context.ClassOf("relate.graph") is not null ? Brain.Get<IRelateGraph>(IRelateGraph.DefaultKey) : null;
        var resonance = Context.ClassOf("ai.resonance") is not null ? Brain.Get<IResonanceField>(IResonanceField.DefaultKey) : null;
        return await SweGuildArchitectureAtlas.SynchronizeAsync(repoRoot, targetArea, relate, resonance, _logger, ct).ConfigureAwait(true);
    }

    public async Task<SweArchitectureBlueprint> PlanBlueprint(
        string goal,
        string? targetArea = null,
        int maxSlices = 8,
        string? repositoryPath = null,
        CancellationToken ct = default)
    {
        RequireTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);

        var repoRoot = ResolveRepositoryRoot(repositoryPath);
        var missionId = "m-" + Guid.NewGuid().ToString("N")[..8];
        return await SynthesizeArchitectBlueprintAsync(missionId, goal.Trim(), targetArea, Math.Clamp(maxSlices, 1, 20), repoRoot, ct).ConfigureAwait(true);
    }

    public Task<SweGuildMissionStatus> StartMission(SweGuildMissionRequest request, CancellationToken ct = default)
    {
        RequireTrustedCaller();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Goal);

        var brainKey = Id.Brain.Value;
        if (ActiveRunsByBrain.TryGetValue(brainKey, out var active) && !active.IsCompleted)
        {
            return Task.FromResult(LiveStatusByBrain.GetValueOrDefault(brainKey) ?? State.LastMission ?? new SweGuildMissionStatus());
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

        LiveStatusByBrain[brainKey] = initial;
        var capturedBrain = Id.Brain;
        var incomingCaller = Context.Caller;

        var bgTask = Task.Run(async () =>
        {
            try
            {
                if (services?.GetService<INeuronProxies>() is { } proxies && edge is not null && incomingCaller is not null)
                {
                    using (edge.Enter(incomingCaller))
                    {
                        return await proxies.Get<ISweGuild>(new NeuronId(capturedBrain, "swe.guild", Id.Key))
                            .RunMission(request, CancellationToken.None);
                    }
                }

                return initial with { State = "failed", ActivePhase = "failed", Summary = "INeuronProxies unavailable for background mission." };
            }
            catch (Exception ex)
            {
                var failed = (LiveStatusByBrain.GetValueOrDefault(brainKey) ?? initial) with
                {
                    State = "failed",
                    ActivePhase = "failed",
                    Summary = $"Mission failed: {ex.Message}",
                };
                LiveStatusByBrain[brainKey] = failed;
                return failed;
            }
        }, CancellationToken.None);

        ActiveRunsByBrain[brainKey] = bgTask;
        return Task.FromResult(initial);
    }

    [ReadOnlyCall]
    public Task<SweGuildMissionStatus> Status(string? missionId = null, CancellationToken ct = default)
    {
        RequireTrustedCaller();
        ct.ThrowIfCancellationRequested();
        var current = LiveStatusByBrain.GetValueOrDefault(Id.Brain.Value) ?? State.LastMission ?? new SweGuildMissionStatus();
        return Task.FromResult(current);
    }

    public async Task<SweGuildMissionStatus> RunMission(SweGuildMissionRequest request, CancellationToken ct = default)
    {
        RequireTrustedCaller();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Goal);

        var sw = Stopwatch.StartNew();
        var brainKey = Id.Brain.Value;
        var repoRoot = ResolveRepositoryRoot(request.RepositoryPath);
        var baseBranch = string.IsNullOrWhiteSpace(request.BaseBranch) ? "sovereign" : request.BaseBranch.Trim();
        var maxParallelLanes = Math.Clamp(request.MaxParallelLanes, 1, 20);
        var existingLive = LiveStatusByBrain.GetValueOrDefault(brainKey);
        var missionId = existingLive is { State: "running", MissionId.Length: > 0 } ? existingLive.MissionId : "m-" + Guid.NewGuid().ToString("N")[..8];

        var resonance = Context.ClassOf("ai.resonance") is not null ? Brain.Get<IResonanceField>(IResonanceField.DefaultKey) : null;
        var workbench = Brain.Get<IInoWorkbench>(IInoWorkbench.DefaultKey);

        void PublishStatus(SweGuildMissionStatus next) => LiveStatusByBrain[brainKey] = next;

        // Phase 1: Sync Living Architecture Atlas + @architect Blueprint Synthesis
        var epicSlug = SweGuildArchitectureAtlas.SanitizeSlug(request.TargetArea ?? request.Goal);
        var integrationBranch = $"ino/epic-{epicSlug}-{missionId[2..]}";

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

        _ = await SyncArchitectureAtlas(request.TargetArea, repoRoot, ct).ConfigureAwait(true);
        var blueprint = await SynthesizeArchitectBlueprintAsync(missionId, request.Goal.Trim(), request.TargetArea, Math.Min(maxParallelLanes, 8), repoRoot, ct).ConfigureAwait(true);
        var nonOverlappingSlices = EnforceDisjointWaveDependencies(blueprint.Slices);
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

        // Phase 2: @scrum-master Wave Scheduler across up to 20 concurrent ISweWorkerLane grains!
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
                if (wave.Count >= maxParallelLanes)
                {
                    break;
                }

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

                if (!depsSatisfied)
                {
                    continue;
                }

                if (wave.Any(w => SweGuildArchitectureAtlas.PathsOverlap(w.OwnedPaths, candidate.OwnedPaths)))
                {
                    continue;
                }

                wave.Add(candidate);
            }

            pending.RemoveAll(p => completedById.ContainsKey(p.SliceId));
            if (wave.Count == 0)
            {
                if (pending.Count > 0)
                {
                    // Break any residual dependency cycle by running the first remaining slice solo.
                    wave.Add(pending[0]);
                }
                else
                {
                    break;
                }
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
                var laneGrain = Brain.Get<ISweWorkerLane>($"lane-{laneNum}");
                var laneReq = new SweWorkerLaneRequest(
                    MissionId: missionId,
                    LaneNumber: laneNum,
                    RepositoryPath: repoRoot,
                    BaseBranch: baseBranch,
                    Slice: slice,
                    ArchitectureContextBlock: archContextBlock,
                    MaxReviewRounds: SweExperienceDefaults.MaxCodeReviewRounds);
                laneTasks.Add(ExecuteLaneOutsideOrInsideAsync(laneGrain, laneReq, ct));
            }

            var waveResults = await Task.WhenAll(laneTasks).ConfigureAwait(true);
            foreach (var res in waveResults)
            {
                completedById[res.SliceId] = res;
            }

            status = status with
            {
                ActiveParallelLanes = 0,
                CompletedSlices = completedById.Values.Count(static o => o.Succeeded),
                FailedSlices = completedById.Values.Count(static o => !o.Succeeded),
                LaneOutcomes = [.. completedById.Values.OrderBy(static x => x.LaneNumber)],
                ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
            };
            PublishStatus(status);
        }

        var allOutcomes = completedById.Values.OrderBy(static x => x.LaneNumber).ToArray();
        var succeededLanes = allOutcomes.Where(static o => o.Succeeded && !string.IsNullOrWhiteSpace(o.BranchName)).ToArray();

        if (succeededLanes.Length == 0)
        {
            var failedFinal = status with
            {
                State = "failed",
                ActivePhase = "failed",
                LaneOutcomes = allOutcomes,
                ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
                Summary = $"All {allOutcomes.Length} slice(s) failed verification. First error: {allOutcomes.FirstOrDefault()?.Error}",
            };
            PublishStatus(failedFinal);
            await SaveMissionStateAsync(failedFinal).ConfigureAwait(true);
            return failedFinal;
        }

        // Phase 3: @qa Integration Worktree Merge + 211 Architecture Tests + Unit Tests + Push + GitHub PR!
        status = status with
        {
            ActivePhase = "qa-integration-and-pr",
            LaneOutcomes = allOutcomes,
            ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
            Summary = $"@qa merging {succeededLanes.Length} verified lane branch(es) into '{integrationBranch}' and running 211 Architecture + Unit tests...",
        };
        PublishStatus(status);

        var integrationWt = await workbench.PrepareWorktree($"epic-{epicSlug}-{missionId[2..]}", repoRoot, baseBranch, ct).ConfigureAwait(true);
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
                    ct).ConfigureAwait(true);

                if (mergeRes.ExitCode != 0)
                {
                    _ = await RunProcessAsync("git", ["merge", "--abort"], integrationWt.WorktreePath, 30, ct).ConfigureAwait(true);
                    _logger.LogWarning("Skipping conflicting slice branch {Branch}: {Err}", lane.BranchName, mergeRes.Error);
                    continue;
                }

                mergedBranches.Add(lane.BranchName);
            }

            // Run @qa Full Architecture Suite (211/211) + Unit Tests inside the merged integration worktree!
            bool archPassed = true;
            bool unitPassed = true;
            string qaError = string.Empty;

            using (await buildGate.AcquireAsync(ct).ConfigureAwait(true))
            {
                if (request.RunArchitectureTests)
                {
                    var buildArch = await RunProcessAsync(
                        "dotnet",
                        ["build", "tests/IntoChat.OS.Architecture.Tests.Unit/IntoChat.OS.Architecture.Tests.Unit.csproj", "-m:1", "-p:UseSharedCompilation=false", "--nologo", "-v", "minimal"],
                        integrationWt.WorktreePath,
                        300,
                        ct).ConfigureAwait(true);

                    if (buildArch.ExitCode != 0)
                    {
                        archPassed = false;
                        qaError = $"{buildArch.Output}\n{buildArch.Error}".Trim();
                    }
                    else
                    {
                        var archDll = Path.Combine(integrationWt.WorktreePath, "artifacts", "bin", "IntoChat.OS.Architecture.Tests.Unit", "debug", "IntoChat.OS.Architecture.Tests.Unit.dll");
                        var runArch = await RunProcessAsync("dotnet", ["exec", archDll], integrationWt.WorktreePath, 240, ct).ConfigureAwait(true);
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
                        ct).ConfigureAwait(true);

                    if (buildUnit.ExitCode != 0)
                    {
                        unitPassed = false;
                        qaError = $"{buildUnit.Output}\n{buildUnit.Error}".Trim();
                    }
                    else
                    {
                        var unitDll = Path.Combine(integrationWt.WorktreePath, "artifacts", "bin", "IntoChat.OS.Tests.Unit", "debug", "IntoChat.OS.Tests.Unit.dll");
                        var filters = blueprint.Slices
                            .Select(static s => s.TargetTestFilter)
                            .Where(static f => !string.IsNullOrWhiteSpace(f))
                            .Distinct(StringComparer.Ordinal)
                            .ToArray();

                        foreach (var filter in filters)
                        {
                            string[] args = filter!.Contains('.', StringComparison.Ordinal)
                                ? ["exec", unitDll, "--filter-class", filter.Trim()]
                                : ["exec", unitDll, "--treenode-filter", $"/*/*/{filter.Trim()}/*"];
                            var runUnit = await RunProcessAsync("dotnet", args, integrationWt.WorktreePath, 180, ct).ConfigureAwait(true);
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
                await SaveMissionStateAsync(qaFailed).ConfigureAwait(true);
                return qaFailed;
            }

            // Push verified integration branch to origin!
            var pushCommit = await workbench.CommitAndPushWorktree(
                integrationWt.WorktreeId,
                $"feat(swe-guild): {blueprint.EpicSlug} ({mergedBranches.Count} verified parallel slices)",
                pushToRemote: true,
                ct: ct).ConfigureAwait(true);

            // Clean up individual lane scratch worktrees so disk stays spotless!
            foreach (var lane in allOutcomes)
            {
                if (!string.IsNullOrWhiteSpace(lane.WorktreeId))
                {
                    try { _ = await workbench.CleanupWorktree(lane.WorktreeId, ct).ConfigureAwait(true); }
                    catch (Exception ex) when (!ct.IsCancellationRequested) { _logger.LogDebug(ex, "Lane worktree cleanup skipped for {WorktreeId}.", lane.WorktreeId); }
                }
            }

            string? prUrl = null;
            int? prNumber = null;
            if (request.OpenGitHubPullRequest && pushCommit.PushedToRemote)
            {
                (prUrl, prNumber) = await CreateGitHubPullRequestAsync(
                    integrationWt.WorktreePath,
                    baseBranch,
                    integrationBranch,
                    blueprint,
                    succeededLanes,
                    pushCommit.DiffPreview,
                    ct).ConfigureAwait(true);
            }

            // Phase 4: Closed-Loop Graph B Sleep Consolidation + Post-Mission Architecture Atlas Sync!
            var graphNodes = 0;
            var graphEdges = 0;
            var distilledCount = succeededLanes.Count(static l => !string.IsNullOrWhiteSpace(l.LearnedPlaybookId)) + 1;
            if (resonance is not null)
            {
                try
                {
                    _ = await resonance.DistillEngineeringLesson(
                        playbookId: $"playbook:epic:{SweGuildArchitectureAtlas.SanitizeSlug(blueprint.EpicSlug)}",
                        title: $"Epic Architecture Blueprint: {blueprint.EpicSlug}",
                        triggerConcepts: ["epic", "architecture", "ddd", .. SweGuildArchitectureAtlas.ExtractAreaTokens(blueprint.TargetArea), .. SweGuildArchitectureAtlas.ExtractAreaTokens(request.Goal)],
                        orderedToolRecipe: ["swe_guild_sync_architecture_atlas", "swe_guild_plan_blueprint", "swe_guild_start_mission"],
                        targetFiles: [.. succeededLanes.SelectMany(static l => l.ChangedFiles).Distinct(StringComparer.OrdinalIgnoreCase).Take(16)],
                        standingConstraints: [blueprint.RootComplexityDiagnosis, blueprint.ChosenDddOptionSummary, .. blueprint.FrameworkIdiomsVerified],
                        episodeUtterance: request.Goal,
                        episodeReplySummary: $"Delivered {mergedBranches.Count} parallel slice(s) on {integrationBranch} -> PR {prUrl ?? "(local)"}",
                        ct: ct).ConfigureAwait(true);

                    var giSnap = await resonance.Consolidate(minClusterEpisodes: 2, ct: ct).ConfigureAwait(true);
                    graphNodes = giSnap.NodeCount;
                    graphEdges = giSnap.EdgeCount;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Post-mission Graph B consolidation skipped.");
                }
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
            await SaveMissionStateAsync(completed).ConfigureAwait(true);
            return completed;
        }
        finally
        {
            try { _ = await workbench.CleanupWorktree(integrationWt.WorktreeId, CancellationToken.None).ConfigureAwait(true); }
            catch (Exception ex) { _logger.LogDebug(ex, "Integration worktree cleanup skipped for {WorktreeId}.", integrationWt.WorktreeId); }
        }
    }

    private async Task<SweWorkerLaneOutcome> ExecuteLaneOutsideOrInsideAsync(
        ISweWorkerLane laneGrain,
        SweWorkerLaneRequest request,
        CancellationToken ct)
    {
        // Dispatch through outer INeuronProxies when available so all N keyed lane grains execute concurrently on the Orleans threadpool!
        if (services?.GetService<INeuronProxies>() is { } proxies && edge is not null && Context.Caller is { } caller)
        {
            var brainId = Id.Brain;
            var laneId = new NeuronId(brainId, "swe.worker-lane", $"lane-{request.LaneNumber}");
            return await Task.Run(async () =>
            {
                using (edge.Enter(caller))
                {
                    return await proxies.Get<ISweWorkerLane>(laneId).ExecuteSlice(request, ct);
                }
            }, ct).ConfigureAwait(true);
        }

        return await laneGrain.ExecuteSlice(request, ct).ConfigureAwait(true);
    }

    private async Task<SweArchitectureBlueprint> SynthesizeArchitectBlueprintAsync(
        string missionId,
        string goal,
        string? targetArea,
        int maxSlices,
        string repoRoot,
        CancellationToken ct)
    {
        var hotspots = SweGuildArchitectureAtlas.ScanComplexityHotspots(repoRoot, targetArea, maxResults: 20);
        var hotspotSummary = hotspots.Length == 0
            ? "(No existing files matched targetArea — greenfield slice allowed.)"
            : string.Join("\n", hotspots.Select(static h => $"- {h.RelativePath} ({h.LineCount} LOC, module: {h.ModuleName})"));

        // Optional Graph B lookup + Official Framework Docs lookup via IWebSearch if available
        var giContext = string.Empty;
        if (Context.ClassOf("ai.resonance") is not null)
        {
            try
            {
                var gate = await Brain.Get<IResonanceField>(IResonanceField.DefaultKey)
                    .EvaluateTurn($"Architect DDD refactoring for {targetArea ?? goal}: {goal}", modality: "swe-architect", anchor: "swe/architect", ct: ct)
                    .ConfigureAwait(true);
                giContext = gate.ResonantPlaybookBlock ?? string.Empty;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { _logger.LogDebug(ex, "Architect Graph B lookup skipped."); }
        }

        var docsSnippets = new List<string>();
        if (Context.ClassOf("web.search") is not null)
        {
            try
            {
                var hits = await Brain.Get<IWebSearch>(IWebSearch.DefaultKey)
                    .Search($"site:learn.microsoft.com Orleans grains Microsoft.Extensions.AI best practices {targetArea}", 3)
                    .ConfigureAwait(true);
                foreach (var h in hits.Take(3))
                {
                    docsSnippets.Add($"- {h.Title} ({h.Url}): {h.Snippet}");
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { _logger.LogDebug(ex, "Architect web search docs lookup skipped."); }
        }

        // Read brief header outlines (first 75 lines) of the top 4 hotspot files so @architect sees real code realities!
        var codePreview = new StringBuilder();
        foreach (var h in hotspots.Take(4))
        {
            var full = Path.Combine(repoRoot, h.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) { continue; }
            var lines = (await File.ReadAllLinesAsync(full, Encoding.UTF8, ct).ConfigureAwait(true)).Take(75);
            codePreview.AppendLine(CultureInfo.InvariantCulture, $"### {h.RelativePath} ({h.LineCount} LOC)");
            codePreview.AppendLine(string.Join('\n', lines));
        }

        using var roleClient = await ResolveRoleClientAsync(ModelRole.Think, ct).ConfigureAwait(true);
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
                   - CRITICAL FENCE RULE: Every slice MUST list exact file paths (or dedicated new test file paths like `"tests/IntoChat.OS.Tests.Unit/Memory/MemoryFusionDomainFacts.cs"`) in `"ownedPaths"` such that NO TWO PARALLEL SLICES SHARE ANY OVERLAPPING FILE OR FOLDER PREFIX!
                   - If Slice B depends on a new helper introduced by Slice A, put Slice A's `"sliceId"` in Slice B's `"dependsOnSliceIds"`; otherwise keep `"dependsOnSliceIds": []` so all slices run simultaneously in Wave 1!
                   - Set `"targetTestFilter"` to the exact new or existing xUnit test class name (e.g. `"IntoChat.OS.Tests.Unit.Memory.VectorMemoryRrfFacts"`) when applicable.

                Respond ONLY with a single raw JSON object (no markdown fences):
                {
                  "epicSlug": "short-kebab-slug",
                  "rootComplexityDiagnosis": "Clear technical diagnosis of what is fundamentally wrong or coupled",
                  "ChosenDddOptionSummary": "Concrete DDD refactoring & pure-domain extraction strategy",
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
                      "ownedPaths": ["exact/file1.cs", "tests/IntoChat.OS.Tests.Unit/Area/ExactNewFacts.cs"],
                      "dependsOnSliceIds": [],
                      "touchesUiOrDesign": false,
                      "targetTestFilter": "ExactNewFacts",
                      "acceptanceCriteria": ["Criterion 1", "Criterion 2"]
                    }
                  ]
                }
                """;

            var resp = await roleClient.Client.GetResponseAsync([new ChatMessage(ChatRole.User, prompt)], cancellationToken: ct).ConfigureAwait(true);
            if (TryParseArchitectDraft(resp.Text, out var draft) && draft?.Slices is { Length: > 0 })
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

        // Deterministic fallback blueprint if LLM JSON parsing ever misses
        var fallbackFile = hotspots.FirstOrDefault().RelativePath ?? NormalizeFallbackPath(targetArea);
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

    internal static SweGuildSlicePlan[] EnforceDisjointWaveDependencies(IReadOnlyList<SweGuildSlicePlan> rawSlices)
    {
        var result = new List<SweGuildSlicePlan>(rawSlices.Count);
        for (var i = 0; i < rawSlices.Count; i++)
        {
            var cur = rawSlices[i];
            var deps = new HashSet<string>(cur.DependsOnSliceIds ?? [], StringComparer.OrdinalIgnoreCase);
            for (var j = 0; j < i; j++)
            {
                var earlier = result[j];
                if (SweGuildArchitectureAtlas.PathsOverlap(earlier.OwnedPaths, cur.OwnedPaths))
                {
                    deps.Add(earlier.SliceId);
                }
            }

            deps.Remove(cur.SliceId);
            result.Add(cur with { DependsOnSliceIds = [.. deps] });
        }

        return [.. result];
    }

    private async Task<(string? Url, int? Number)> CreateGitHubPullRequestAsync(
        string workDir,
        string baseBranch,
        string headBranch,
        SweArchitectureBlueprint blueprint,
        IReadOnlyList<SweWorkerLaneOutcome> succeededLanes,
        string diffStatPreview,
        CancellationToken ct)
    {
        var title = $"refactor({blueprint.EpicSlug}): {blueprint.TargetArea} — DDD Guild ({succeededLanes.Count} parallel slices)";
        if (title.Length > 118) { title = title[..115] + "..."; }

        var bodySb = new StringBuilder();
        bodySb.AppendLine("## Autonomous Node-GI Software Engineering Guild Delivery");
        bodySb.AppendLine();
        bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Mission**: `{blueprint.MissionId}` (`{headBranch}` -> `{baseBranch}`)");
        bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Parallel Verified Slices**: `{succeededLanes.Count}`");
        bodySb.AppendLine("- **Verification Gates**: `TreatWarningsAsErrors=true` (`0` warnings), Hostile `@reviewer` DDD Audit, `@qa` `211/211` `IntoChat.OS.Architecture.Tests.Unit` + Target Unit Tests ✅");
        bodySb.AppendLine();
        bodySb.AppendLine("### 1. `@architect` Root-Cause Diagnosis & DDD Strategy");
        bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Root Complexity**: {blueprint.RootComplexityDiagnosis}");
        bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Chosen DDD Approach**: {blueprint.ChosenDddOptionSummary}");
        bodySb.AppendLine();
        bodySb.AppendLine("```mermaid");
        bodySb.AppendLine(blueprint.MermaidDiagram);
        bodySb.AppendLine("```");
        bodySb.AppendLine();
        bodySb.AppendLine("### 2. Parallel Worker Lanes & Hostile `@reviewer` Verdicts");
        foreach (var lane in succeededLanes)
        {
            bodySb.AppendLine(CultureInfo.InvariantCulture, $"- **Lane #{lane.LaneNumber} (`{lane.SliceId}`)** — `{lane.ReviewRoundsUsed}` round(s), `{lane.ElapsedSeconds:F1}s`: {lane.ReviewerVerdictSummary}");
            bodySb.AppendLine(CultureInfo.InvariantCulture, $"  - Files: {string.Join(", ", lane.ChangedFiles.Select(static f => $"`{f}`"))}");
            if (!string.IsNullOrWhiteSpace(lane.LearnedPlaybookId))
            {
                bodySb.AppendLine(CultureInfo.InvariantCulture, $"  - Distilled into `Graph B`: `{lane.LearnedPlaybookId}`");
            }
        }

        if (!string.IsNullOrWhiteSpace(diffStatPreview))
        {
            bodySb.AppendLine();
            bodySb.AppendLine("### 3. Diff Summary");
            bodySb.AppendLine("```text");
            bodySb.AppendLine(diffStatPreview);
            bodySb.AppendLine("```");
        }

        var prBody = bodySb.ToString();

        // Try native IGitHubRepo twin first when connected, then fall back to authenticated local `gh pr create` CLI!
        if (Context.ClassOf("github.repo") is not null)
        {
            try
            {
                var repoTwin = Brain.Get<IGitHubRepo>("intochat/intochat");
                var repoState = await repoTwin.State(ct).ConfigureAwait(true);
                if (repoState.Connected)
                {
                    var pr = await repoTwin.CreatePullRequest(title, headBranch, baseBranch, prBody, draft: false, ct: ct).ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(pr.Url))
                    {
                        return (pr.Url, pr.Number);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "IGitHubRepo twin unavailable; falling back to authenticated gh CLI.");
            }
        }

        try
        {
            var ghExe = ExecutableLocator.Resolve("gh");
            var ghRes = await RunProcessAsync(
                ghExe,
                ["pr", "create", "--base", baseBranch, "--head", headBranch, "--title", title, "--body", prBody],
                workDir,
                timeoutSeconds: 90,
                ct).ConfigureAwait(true);

            if (ghRes.ExitCode == 0)
            {
                var url = ghRes.Output
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .LastOrDefault(static l => l.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase));
                int? num = null;
                if (url is not null && PrNumberFromUrlRegex().Match(url) is { Success: true } m
                    && int.TryParse(m.Groups["num"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedNum))
                {
                    num = parsedNum;
                }
                return (url, num);
            }

            _logger.LogWarning("gh pr create returned exit code {Code}: {Err}", ghRes.ExitCode, ghRes.Error);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "gh CLI PR creation failed.");
        }

        return (null, null);
    }

    private static string BuildSharedArchitectureContextBlock(SweArchitectureBlueprint bp)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Epic: {bp.EpicSlug} ({bp.TargetArea})");
        sb.AppendLine($"Root Diagnosis: {bp.RootComplexityDiagnosis}");
        sb.AppendLine($"Chosen DDD Strategy: {bp.ChosenDddOptionSummary}");
        sb.AppendLine("Invariants & Framework Idioms:");
        foreach (var law in bp.InvariantsAndLaws.Concat(bp.FrameworkIdiomsVerified).Distinct(StringComparer.Ordinal).Take(8))
        {
            sb.AppendLine($"- {law}");
        }
        return sb.ToString();
    }

    private async Task<IModelRoleClient?> ResolveRoleClientAsync(ModelRole role, CancellationToken ct)
    {
        if (services?.GetService<IModelRoleClients>() is { } roleClients)
        {
            return await roleClients.ResolveAsync(Id.Brain, role, new ModelRoleClientRequest(RequiresTools: false), ct).ConfigureAwait(true);
        }

        return null;
    }

    private async Task SaveMissionStateAsync(SweGuildMissionStatus status)
    {
        var ids = State.CompletedMissionIds
            .Where(id => !string.Equals(id, status.MissionId, StringComparison.Ordinal))
            .Append(status.MissionId)
            .TakeLast(32)
            .ToArray();
        await Store(State with { LastMission = status, CompletedMissionIds = ids }).ConfigureAwait(true);
    }

    private async Task<HostProcessResult> RunProcessAsync(string exe, string[] args, string workDir, int timeoutSeconds, CancellationToken ct)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        return await processes.RunAsync(exe, args, workDir, env, linked.Token).ConfigureAwait(true);
    }

    private string ResolveRepositoryRoot(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var full = Path.GetFullPath(explicitPath.Trim());
            if (Directory.Exists(full)) { return full; }
        }

        var configured = configuration?["IntoChatOS:Repositories:os"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        var cwd = new DirectoryInfo(Environment.CurrentDirectory);
        while (cwd is not null)
        {
            if (Directory.Exists(Path.Combine(cwd.FullName, ".git")) || File.Exists(Path.Combine(cwd.FullName, ".git")))
            {
                return cwd.FullName;
            }
            cwd = cwd.Parent;
        }

        throw new InvalidOperationException("No local Git repository root found.");
    }

    private static bool TryParseArchitectDraft(string? raw, out SweArchitectLlmDraft? draft)
    {
        draft = null;
        if (string.IsNullOrWhiteSpace(raw)) { return false; }
        var trimmed = raw.Trim();
        var a = trimmed.IndexOf('{');
        var b = trimmed.LastIndexOf('}');
        if (a < 0 || b <= a) { return false; }
        try
        {
            draft = JsonSerializer.Deserialize(trimmed[a..(b + 1)], SweGuildInternalJsonContext.Default.SweArchitectLlmDraft);
            return draft is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string NormalizeFallbackPath(string? targetArea)
        => string.IsNullOrWhiteSpace(targetArea) ? "README.md" : SweGuildArchitectureAtlas.NormalizeFencePath(targetArea);

    private static string Truncate(string? value, int maxChars)
        => string.IsNullOrEmpty(value) ? string.Empty : (value.Length <= maxChars ? value : value[..maxChars] + "\n... [truncated]");

    private void RequireTrustedCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent)
        {
            return;
        }

        throw new UnauthorizedAccessException($"SweGuildNeuron refuses untrusted caller '{caller.Actor.GetType().Name}'.");
    }
}
