using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Log;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Flows.Rules;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using IntoChat.OS.Host.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

/// <summary>
/// Autonomous multi-stage engineering durable flow (<c>flow.engineer</c>) orchestrating 1..N isolated worktrees
/// across brainstorm/plan, optional human plan ratification, worktree preparation, 2-level parallel InoNative
/// (or optional CLI) slice execution, build/test, live verification, deterministic candidate scoring/ranking,
/// human candidate promotion, SessionJournal writeback, and SHA-bound human approval before branch push, draft PR, and cleanup.
/// </summary>
[DigitalBrain.Neurons.Neuron(Alias)]
// The collaborators the host must provide come first. The optional ones are brain context a host may inject; without
// them the flow asks the brain's own neurons on its turn.
internal sealed class EngineerFlow(
    IWorkTree workTree,
    IEngineerPlanner planner,
    IEngineerBuildVerifier buildVerifier,
    ILiveVerifier liveVerifier,
    IWorktreeRoslyn roslyn,
    EngineeringHarnesses harnesses,
    IConfirmationRequests? confirmationRequests = null,
    IRepository? repository = null,
    ChangePolicy? changePolicy = null,
    IWorkingMemory? workingMemory = null,
    IUiIntrospector? uiIntrospector = null,
    IKnowledgeStore? knowledgeStore = null,
    ISessionJournal? sessionJournal = null,
    IRoslyn? diffReviewer = null) : Flow<EngineerRun>, IFlowStarter, IEngineerFlow
{
    public const string Alias = IEngineerRuns.EngineerFlow;
    public const string ConfirmationKind = "engineer.publish";
    public const int MaxBuildRepairRounds = 3;
    public const int MaxSelfReviewRepairRounds = 3;
    private const string PlanPrefix = "app:engineer";

    public static readonly TimeSpan ApprovalWindow = EngineerPipelineStages.DefaultApprovalWindow;

    // How long a run waits at live-verify before it looks again for a live environment.
    public static readonly TimeSpan LiveEnvironmentRecheck = TimeSpan.FromMinutes(30);

    public const string LiveVerifyNotAvailableReason =
        "live-verify not available: no live environment is configured on this installation (no candidate verifier and no live endpoint), so the change was NOT live-verified; build-and-test still gated it and a person still approves it.";

    public static readonly string[] Names = EngineerPipelineStages.Names;

    internal static readonly JsonSerializerOptions Json = EngineerPipelineStages.Json;

    private static readonly ILogger ConsoleLogger = OsConsoleLog.For<EngineerFlow>();

    protected override IReadOnlyList<string> Steps => Names;

    private IConfirmationRequests ConfirmationRequests =>
        confirmationRequests ?? Context.Get<IConfirmationRequests>(IConfirmationRequests.Of(Id.Brain));

    // Every gate is on unless the payload switches one off, and only a person or the kernel may do that: the run then records who.
    public async Task StartFromJson(string title, string owner, string? parentFlowId, string innerJson)
    {
        var run = EngineerRun.FromUntrustedJson(innerJson, Json);
        var caller = Context.Caller;
        await Check("Start", new PersonSwitchesVerificationOff(run.Verification, caller)).ConfigureAwait(true);
        if (run.Verification.SkipsAny)
        {
            run = run.WithVerificationSkippedBy(DigitalBrain.Access.CallerRules.ActsFor(caller) ?? "kernel");
        }

        await Start(title, owner, parentFlowId, run).ConfigureAwait(true);
    }

    public Task<FlowHead> Head() => Task.FromResult(EngineerPipelineStages.BuildHead(
        Names,
        State.Owner,
        State.TraceId,
        State.ParentFlowId,
        State.Started,
        State.Inner,
        State.Title,
        State.Status,
        State.Done,
        State.Ended));

    public async Task RatifyPlan(
        string[]? approvedCleanupTargets = null,
        EngineerTaskSlice[]? slices = null,
        string? ratifiedBy = null)
    {
        if (State.IsOver)
        {
            throw new InvalidOperationException($"Cannot ratify plan on finished flow '{Id}' ({State.Status}).");
        }

        var currentInner = State.Inner;
        var basePlan = currentInner.Plan
            ?? throw new InvalidOperationException($"Flow '{Id}' does not have a drafted EngineerTaskPlan to ratify yet.");

        var effectiveCleanup = approvedCleanupTargets
            ?? currentInner.RatifiedPlan?.CleanupTargets
            ?? basePlan.CleanupTargets
            ?? currentInner.RequestedCleanupTargets
            ?? [];
        var effectiveSlices = slices is { Length: > 0 }
            ? slices
            : currentInner.RatifiedPlan?.Slices is { Length: > 0 } existingSlices
                ? existingSlices
                : EngineerTaskSlices.FromTaskPlan(basePlan);

        await Check("RatifyPlan", new NoOverlappingFileSlices(effectiveSlices)).ConfigureAwait(true);

        var candidatePlan = basePlan with
        {
            CleanupTargets = effectiveCleanup,
            Slices = effectiveSlices,
        };
        var maxFiles = Math.Max(
            ResolvePolicy(currentInner.Repository?.Value).MaxChangedFiles,
            effectiveCleanup.Length + effectiveSlices.SelectMany(static s => s.OwnedPaths ?? []).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        if (candidatePlan.Validate(maxFiles) is { } validationError)
        {
            throw new ArgumentException(validationError, nameof(slices));
        }

        var ratified = new RatifiedPlan(
            Goal: currentInner.Goal,
            ArchitectureSummary: candidatePlan.ArchitectureSummary,
            CleanupTargets: effectiveCleanup,
            Slices: effectiveSlices,
            Ratified: true,
            RatifiedBy: string.IsNullOrWhiteSpace(ratifiedBy) ? "owner" : ratifiedBy.Trim(),
            RatifiedAt: Context.Time.GetUtcNow(),
            Harness: currentInner.Harness,
            CodeGraphDigest: candidatePlan.CodeGraphDigest ?? currentInner.RatifiedPlan?.CodeGraphDigest);

        var nextInner = currentInner.WithPlan(candidatePlan).WithRatifiedPlan(ratified);
        await Save(
            State with { Inner = nextInner },
            new FlowStep(
                Id.ToString(),
                "brainstorm-and-plan",
                StepOutcome.Started,
                string.Create(CultureInfo.InvariantCulture, $"Ratified plan ({effectiveSlices.Length} slice(s), {effectiveCleanup.Length} cleanup target(s))."))).ConfigureAwait(true);

        if (State is { Status: FlowStatus.Waiting, Waiting: { Step: "brainstorm-and-plan", Reason: WaitReason.External } })
        {
            await Resume("brainstorm-and-plan", WaitOutcome.Approved, ratified.RatifiedBy).ConfigureAwait(true);
        }
    }

    public async Task SelectCandidate(int candidateIndex)
    {
        if (State.IsOver)
        {
            throw new InvalidOperationException($"Cannot select a candidate on finished flow '{Id}' ({State.Status}).");
        }

        var currentInner = State.Inner;
        var nextInner = currentInner.SelectCandidate(candidateIndex);
        var winner = nextInner.SelectedInstance
            ?? throw new InvalidOperationException($"Candidate index {candidateIndex} is unavailable.");

        if (State is { Status: FlowStatus.Waiting, Waiting: { Step: "approval-gate", Reason: WaitReason.Approval } waiting })
        {
            var verifiedCommit = winner.Commit
                ?? throw new InvalidOperationException($"Candidate w{candidateIndex + 1} has no verified CommitSha.");

            var candidateReview = winner.SelfReview
                ?? await LocalSelfReview.ReviewUnifiedDiffOrFallback(
                    ResolveSyntaxReviewerOnGrainTurn(),
                    verifiedCommit.HostRenderedDiff).ConfigureAwait(true);
            if (candidateReview.HasBlocking)
            {
                throw new InvalidOperationException(
                    $"Cannot promote candidate w{candidateIndex + 1}: local self-review blocked with {candidateReview.BlockingCount} blocking finding(s):\n{candidateReview.FormatForCard()}");
            }

            if (winner.SelfReview is null)
            {
                var patchedInstances = nextInner.Instances
                    .Select(i => i.InstanceIndex == winner.InstanceIndex ? i with { SelfReview = candidateReview } : i)
                    .ToArray();
                nextInner = nextInner.WithUpdatedInstances(patchedInstances, nextInner.SelectedInstanceIndex);
                winner = nextInner.SelectedInstance!;
            }

            var previousPlanId = waiting.ConfirmationPlanId ?? currentInner.Approval?.PlanId;
            if (currentInner.SelectedInstanceIndex == candidateIndex
                && !string.IsNullOrWhiteSpace(previousPlanId)
                && previousPlanId.EndsWith(":" + verifiedCommit.Commit.Value, StringComparison.Ordinal))
            {
                return;
            }

            EngineerPipelineStages.EnsureCardAcceptsDiff(
                nextInner.ToSelectedChange,
                verifiedCommit,
                "approval-gate");

            var now = Context.Time.GetUtcNow();
            var expires = waiting.Expires ?? now.Add(ApprovalWindow);
            var runId = EffectiveRunId(nextInner);
            var basePlanId = BuildPlanId(runId, verifiedCommit.Commit.Value);
            var requests = ConfirmationRequests;
            var existingOutcome = await requests.Outcome(basePlanId).ConfigureAwait(true);

            var newPlanId = existingOutcome is null && !string.Equals(basePlanId, previousPlanId, StringComparison.Ordinal)
                ? basePlanId
                : EngineerPipelineStages.BuildPlanId(
                    string.Create(CultureInfo.InvariantCulture, $"{PlanPrefix}:r{Math.Max(1, nextInner.ApprovalRevision)}"),
                    runId,
                    verifiedCommit.Commit.Value);

            nextInner = nextInner.WithApprovalPending(newPlanId, expires);
            var nextWaiting = waiting with { ConfirmationPlanId = newPlanId, Expires = expires };
            var signals = new List<Signal>
            {
                new FlowWaiting(Id.ToString(), "approval-gate", WaitReason.Approval, newPlanId),
            };
            if (winner.Lease is { } winnerLease)
            {
                signals.Add(new FlowSubject(Id.ToString(), $"{winnerLease.RepositoryId}:{winnerLease.BranchName}"));
            }

            await Save(State with { Waiting = nextWaiting, Inner = nextInner }, signals).ConfigureAwait(true);

            if (!string.IsNullOrWhiteSpace(previousPlanId)
                && !string.Equals(previousPlanId, newPlanId, StringComparison.Ordinal))
            {
                await requests.Withdraw(previousPlanId).ConfigureAwait(true);
            }

            var remainingWindow = expires > now ? expires - now : TimeSpan.FromSeconds(1);
            var remintedPlan = PlanFor("approval-gate", nextInner) with
            {
                Id = newPlanId,
                Expiry = remainingWindow,
            };
            await requests.Request(remintedPlan).ConfigureAwait(true);
            return;
        }

        if (ReferenceEquals(nextInner, currentInner) || nextInner == currentInner)
        {
            return;
        }

        Signal updateSignal = winner.Lease is { } selectedLease
            ? new FlowSubject(Id.ToString(), $"{selectedLease.RepositoryId}:{selectedLease.BranchName}")
            : new FlowStep(Id.ToString(), State.Current ?? "implement-tasks", StepOutcome.Started, string.Create(CultureInfo.InvariantCulture, $"Selected candidate w{candidateIndex + 1}."));

        await Save(State with { Inner = nextInner }, updateSignal).ConfigureAwait(true);
    }

    protected override async Task<StepResult<EngineerRun>> Run(string step, EngineerRun inner, CancellationToken ct)
    {
        try
        {
            return step switch
            {
                "brainstorm-and-plan" => await BrainstormAndPlanStepAsync(inner, ct).ConfigureAwait(true),
                "prepare-worktree" => await PrepareWorktreeStepAsync(inner, ct).ConfigureAwait(true),
                "implement-tasks" => await ImplementTasksStepAsync(inner, ct).ConfigureAwait(true),
                "build-and-test" => await BuildAndTestStepAsync(inner, ct).ConfigureAwait(true),
                "live-verify" => await LiveVerifyStepAsync(inner, ct).ConfigureAwait(true),
                "approval-gate" => await ApprovalGateStepAsync(step, inner, ct).ConfigureAwait(true),
                "push" => await PushStepAsync(inner, ct).ConfigureAwait(true),
                "pr" => await PullRequestStepAsync(inner, ct).ConfigureAwait(true),
                "clean" => await CleanStepAsync(inner, ct).ConfigureAwait(true),
                _ => throw new FlowFailed(step, $"Unknown EngineerFlow step '{step}'."),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !Context.Interrupts(ex))
        {
            var activeLeases = inner.Instances
                .Select(static i => i.Lease)
                .OfType<WorkTreeLease>()
                .ToArray();
            await EngineerPipelineStages.CleanupFailedLeasesBestEffortAsync(
                workTree,
                activeLeases,
                inner.Publication?.Cleaned == true,
                ConsoleLogger).ConfigureAwait(true);

            if (ex is FlowFailed)
            {
                throw;
            }

            throw new FlowFailed(step, ex.Message);
        }
    }

    protected override ConfirmationPlan PlanFor(string step, EngineerRun inner)
    {
        var winner = inner.SelectedInstance
            ?? throw new InvalidOperationException("Cannot raise Engineer confirmation plan without a verified candidate instance.");
        var verifiedCommit = winner.Commit?.Commit
            ?? throw new InvalidOperationException("Cannot raise Engineer confirmation plan without a verified CommitSha.");
        var planId = inner.Approval?.PlanId is { Length: > 0 } existing && existing.EndsWith(":" + verifiedCommit.Value, StringComparison.Ordinal)
            ? existing
            : BuildPlanId(EffectiveRunId(inner), verifiedCommit.Value);

        var plan = EngineerPipelineStages.BuildConfirmationPlan(
            planId,
            ConfirmationKind,
            "Discard Worktrees",
            ApprovalWindow,
            inner.ToSelectedChange(),
            verifiedCommit,
            winner.SelfReview);

        // The person who approves reads first what was not checked.
        return inner.Verification.LeavesUnchecked ? plan with { Body = inner.Verification.Describe() + "\n\n" + plan.Body } : plan;
    }

    // A gate the run's policy switches off is done as a skipped step: journaled with the reason, never run.
    private static StepResult<EngineerRun>? SkippedByPolicy(string gate, EngineerRun inner)
        => inner.Verification.Runs(gate)
            ? null
            : new StepResult<EngineerRun>(
                inner,
                Disposition: StepDisposition.Skip,
                Reason: $"{gate} switched off by {inner.Verification.SkippedBy ?? "the starter"} when the run was started; this gate did not run.");

    public static string BuildPlanId(string runId, string commitSha)
        => EngineerPipelineStages.BuildPlanId(PlanPrefix, runId, commitSha);

    private async Task<StepResult<EngineerRun>> BrainstormAndPlanStepAsync(EngineerRun inner, CancellationToken ct)
    {
        if (inner.Repository is null)
        {
            throw new FlowFailed("brainstorm-and-plan", "Repository id is required.");
        }

        if (string.IsNullOrWhiteSpace(inner.Goal))
        {
            throw new FlowFailed("brainstorm-and-plan", "Goal description is required.");
        }

        var policy = ResolvePolicy(inner.Repository.Value);
        if (inner.Plan is not null && inner.RatifiedPlan is { Ratified: true } && inner.Plan.Validate(policy.MaxChangedFiles) is null)
        {
            return inner.Advance();
        }

        EngineerTaskPlan plan;
        if (inner.Plan is not null && inner.Plan.Validate(policy.MaxChangedFiles) is null)
        {
            plan = inner.Plan;
        }
        else
        {
            var activePlanner = planner;
            var allowed = policy.AllowedExtensions.Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (activePlanner is EngineerPlanner stagePlanner)
            {
                var wm = ResolveWorkingMemoryOnGrainTurn();
                var preHydratedMemory = await stagePlanner.HydrateMemoryBriefAsync(
                    inner.Repository.Value,
                    inner.Goal,
                    Id.Brain,
                    wm,
                    ct).ConfigureAwait(true);
                var brainId = Id.Brain;
                plan = await Task.Run(
                    () => stagePlanner.PlanWithContextAsync(
                        inner.Repository.Value,
                        inner.Goal,
                        allowed,
                        policy.MaxChangedFiles,
                        brainId,
                        workTree,
                        roslyn,
                        workingMemoryOverride: null,
                        preHydratedMemory: preHydratedMemory,
                        repositoryPathOverride: null,
                        ct),
                    ct).ConfigureAwait(true);
            }
            else
            {
                plan = await Task.Run(
                    () => activePlanner.PlanAsync(inner.Repository.Value, inner.Goal, allowed, policy.MaxChangedFiles, ct),
                    ct).ConfigureAwait(true);
            }
        }

        var slices = inner.RequestedSlices is { Length: > 0 }
            ? inner.RequestedSlices
            : plan.Slices is { Length: > 0 }
                ? plan.Slices
                : EngineerTaskSlices.FromTaskPlan(plan);
        var cleanupTargets = MergeCleanupTargets(inner.RequestedCleanupTargets, plan.CleanupTargets, slices, policy.MaxChangedFiles);

        var disjointRule = new NoOverlappingFileSlices(slices);
        if (disjointRule.Broken)
        {
            throw new FlowFailed("brainstorm-and-plan", $"{disjointRule.Name}: {disjointRule.Message}");
        }

        var enrichedPlan = plan with
        {
            CleanupTargets = cleanupTargets,
            Slices = slices,
        };
        if (enrichedPlan.Validate(policy.MaxChangedFiles) is { } validationError)
        {
            throw new FlowFailed("brainstorm-and-plan", validationError);
        }

        if (inner.RequirePlanRatification && inner.RatifiedPlan is not { Ratified: true })
        {
            var draft = new RatifiedPlan(
                Goal: inner.Goal,
                ArchitectureSummary: enrichedPlan.ArchitectureSummary,
                CleanupTargets: cleanupTargets,
                Slices: slices,
                Ratified: false,
                RatifiedBy: null,
                RatifiedAt: null,
                Harness: inner.Harness,
                CodeGraphDigest: enrichedPlan.CodeGraphDigest);
            var waitingInner = inner.WithPlan(enrichedPlan).WithDraftPlan(draft);
            var ratifyWaitId = $"plan:ratify:{EffectiveRunId(waitingInner)}";
            return new StepResult<EngineerRun>(
                waitingInner,
                new Waiting("brainstorm-and-plan", WaitReason.External, null, ratifyWaitId),
                Disposition: StepDisposition.Wait);
        }

        var autoRatified = new RatifiedPlan(
            Goal: inner.Goal,
            ArchitectureSummary: enrichedPlan.ArchitectureSummary,
            CleanupTargets: cleanupTargets,
            Slices: slices,
            Ratified: true,
            RatifiedBy: "auto",
            RatifiedAt: Context.Time.GetUtcNow(),
            Harness: inner.Harness,
            CodeGraphDigest: enrichedPlan.CodeGraphDigest);

        return inner.WithPlan(enrichedPlan).WithRatifiedPlan(autoRatified).Advance();
    }

    private async Task<StepResult<EngineerRun>> PrepareWorktreeStepAsync(EngineerRun inner, CancellationToken ct)
    {
        if (inner.Plan is null)
        {
            throw new FlowFailed("prepare-worktree", "EngineerTaskPlan is required before preparing worktrees.");
        }

        var runId = EffectiveRunId(inner);
        var existingLeases = inner.Instances.Select(static i => i.Lease).OfType<WorkTreeLease>().ToArray();
        var (leases, subject) = await EngineerPipelineStages.PrepareWorktreesAsync(
            workTree,
            inner.Repository,
            inner.Goal,
            runId,
            inner.InstanceCount,
            inner.RequestedBaseBranch,
            existingLeases,
            Id.ToString(),
            "prepare-worktree",
            ct,
            inner.RequestedBackend).ConfigureAwait(true);

        return inner.WithLeases(runId, leases).Advance(subject);
    }

    private async Task<StepResult<EngineerRun>> ImplementTasksStepAsync(EngineerRun inner, CancellationToken ct)
    {
        _ = inner.Plan ?? throw new FlowFailed("implement-tasks", "EngineerTaskPlan is missing.");
        if (inner.Instances.Length == 0)
        {
            throw new FlowFailed("implement-tasks", "No prepared worktree instances available.");
        }

        var ratifiedPlan = RatifiedOrAuto(inner);
        var disjointRule = new NoOverlappingFileSlices(ratifiedPlan.Slices);
        if (disjointRule.Broken)
        {
            throw new FlowFailed("implement-tasks", $"{disjointRule.Name}: {disjointRule.Message}");
        }

        // Pre-Flight Brain Hydration ONCE per mission on the grain turn, shared across all worktrees & slices!
        var hydratedSnapshot = await HydrateMissionBrainSnapshotAsync(inner, ct).ConfigureAwait(true);
        var run = InstanceRun(inner, ratifiedPlan, hydratedSnapshot);
        var instanceRuns = inner.Instances.Select(instance => Task.Run(
            async () =>
            {
                var lease = instance.Lease ?? throw new InvalidOperationException($"WorkTreeLease missing on instance {instance.InstanceIndex}.");
                await WorkTreeService.VerifyTripleGitLockAsync(lease, ct).ConfigureAwait(true);
                return await EngineerPipelineStages.ImplementAsync(run, instance, ct).ConfigureAwait(true);
            },
            ct)).ToArray();

        var completedInstances = await Task.WhenAll(instanceRuns).ConfigureAwait(true);
        if (completedInstances.All(static i => i.Commit is null || string.Equals(i.Status, "failed", StringComparison.Ordinal)))
        {
            var reason = completedInstances.Select(static i => i.FailureDetail).FirstOrDefault(static d => !string.IsNullOrWhiteSpace(d))
                ?? "All worktree instances failed during implement-tasks.";
            throw new FlowFailed("implement-tasks", reason);
        }

        var nextSelected = EngineerRun.SelectDefaultWinnerIndex(completedInstances);
        var updated = inner
            .WithMatchedProjectBrief(hydratedSnapshot.MatchedProjectBriefKey)
            .WithUpdatedInstances(completedInstances, nextSelected);

        if (updated.SelectedInstance?.Commit is { } selectedCommit)
        {
            EngineerPipelineStages.EnsureCardAcceptsDiff(
                updated.ToSelectedChange,
                selectedCommit,
                "implement-tasks");
        }

        return updated.Advance();
    }

    private ChangePolicy ResolvePolicy(string? repositoryId)
        => changePolicy ?? ChangePolicy.ForRepository(repositoryId);

    // An unratified run (one started before ratification existed) runs the drafted plan as auto-ratified.
    private RatifiedPlan RatifiedOrAuto(EngineerRun inner)
        => inner.RatifiedPlan ?? new RatifiedPlan(
            Goal: inner.Goal,
            ArchitectureSummary: inner.Plan?.ArchitectureSummary ?? string.Empty,
            CleanupTargets: inner.Plan?.CleanupTargets ?? [],
            Slices: inner.Plan is { } plan ? EngineerTaskSlices.FromTaskPlan(plan) : [],
            Ratified: true,
            RatifiedBy: "auto",
            RatifiedAt: Context.Time.GetUtcNow(),
            Harness: inner.Harness);

    private EngineerInstanceRun InstanceRun(EngineerRun inner, RatifiedPlan plan, InoHydratedBrainSnapshot hydrated)
        => new(
            FlowId: Id.ToString(),
            RunId: EffectiveRunId(inner),
            Brain: Id.Brain,
            Repository: inner.Repository,
            Goal: inner.Goal,
            RequestedBaseBranch: inner.RequestedBaseBranch,
            HarnessKind: inner.Harness,
            TotalInstances: inner.Instances.Length,
            Plan: plan,
            BrainContext: hydrated.CompactContext,
            Harness: harnesses.For(inner.Harness),
            WorkTree: workTree,
            Gates: new EngineerEditGates(roslyn, ResolveUiIntrospectorOnGrainTurn(), ResolvePolicy(inner.Repository?.Value)),
            OnProgress: PublishProgressLive());

    // Harness progress is published on the grain's scheduler while the harness itself runs off the grain turn.
    private Func<OperationProgressed, Task> PublishProgressLive()
    {
        var grainScheduler = TaskScheduler.Current;
        return signal => Task.Factory.StartNew(
            async () =>
            {
                try
                {
                    await Publish(signal).ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    ConsoleLogger.LogDebug(ex, "Skipping live OperationProgressed publish on stopping grain.");
                }
            },
            CancellationToken.None,
            TaskCreationOptions.None,
            grainScheduler).Unwrap();
    }

    private static string[] MergeCleanupTargets(
        string[]? requestedCleanup,
        string[]? plannedCleanup,
        IReadOnlyList<EngineerTaskSlice> slices,
        int maxChangedFiles)
    {
        if (requestedCleanup is { Length: > 0 })
        {
            if (plannedCleanup is not { Length: > 0 })
            {
                return requestedCleanup;
            }

            var sliceDistinctCount = slices
                .SelectMany(static s => s.OwnedPaths ?? [])
                .Select(EngineerTaskSlices.NormalizePath)
                .Where(static p => p.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            var merged = new List<string>(requestedCleanup);
            foreach (var candidate in plannedCleanup)
            {
                if (merged.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (sliceDistinctCount + merged.Count >= maxChangedFiles)
                {
                    break;
                }

                merged.Add(candidate);
            }

            return [.. merged];
        }

        return plannedCleanup ?? [];
    }

    private IWorkingMemory? ResolveWorkingMemoryOnGrainTurn()
        => workingMemory ?? OwnNeuron<IWorkingMemory>(IWorkingMemory.NeuronIdOf(Id.Brain));

    private IUiIntrospector? ResolveUiIntrospectorOnGrainTurn()
        => uiIntrospector ?? OwnNeuron<IUiIntrospector>(IUiIntrospector.NeuronIdOf(Id.Brain));

    private T? OwnNeuron<T>(NeuronId id) where T : class
        => Implements<T>(id) ? Context.Get<T>(id) : null;

    private Task<InoHydratedBrainSnapshot> HydrateMissionBrainSnapshotAsync(EngineerRun inner, CancellationToken ct)
        => InoNativeHarness.HydrateBrainContextAsync(
            Id.Brain,
            inner.Repository?.Value ?? "os",
            inner.Goal,
            ResolveWorkingMemoryOnGrainTurn(),
            ResolveUiIntrospectorOnGrainTurn(),
            knowledgeStore ?? OwnNeuron<IKnowledgeStore>(new NeuronId(Id.Brain, "ai.knowledge-store", InoNativeHarness.KnowledgeStoreKey)),
            ConsoleLogger,
            ct);

    private async Task TryRecordSessionMilestoneOnGrainTurnAsync(
        EngineerRun inner,
        string[] deliverables,
        string[] decisions,
        string[]? openThreads,
        string[]? resolvedThreads)
    {
        var journal = sessionJournal ?? OwnNeuron<ISessionJournal>(ISessionJournal.NeuronIdOf(Id.Brain));
        if (journal is null)
        {
            return;
        }

        await InoNativeHarness.RecordMilestoneBestEffortAsync(
            journal,
            Id.ToString(),
            inner.Goal,
            inner.MatchedProjectBriefKey,
            deliverables,
            decisions,
            openThreads,
            resolvedThreads,
            ConsoleLogger).ConfigureAwait(true);
    }

    private async Task<StepResult<EngineerRun>> BuildAndTestStepAsync(EngineerRun inner, CancellationToken ct)
    {
        if (SkippedByPolicy(EngineerVerificationPolicy.BuildAndTestGate, inner) is { } skipped)
        {
            return skipped;
        }

        var hydratedSnapshot = await HydrateMissionBrainSnapshotAsync(inner, ct).ConfigureAwait(true);
        var run = InstanceRun(inner, RatifiedOrAuto(inner), hydratedSnapshot);
        var tasks = inner.Instances.Select(instance => Task.Run(
            () => EngineerPipelineStages.BuildAndRepairAsync(run, instance, buildVerifier, ct),
            ct)).ToArray();

        var results = await Task.WhenAll(tasks).ConfigureAwait(true);
        var passing = results.Where(static i => i.Build is { Succeeded: true } && i.Commit is not null).ToArray();
        if (passing.Length == 0)
        {
            var detail = results.Select(static i => i.FailureDetail).FirstOrDefault(static d => !string.IsNullOrWhiteSpace(d))
                ?? "All worktree instances failed build-and-test verification.";
            throw new FlowFailed("build-and-test", detail);
        }

        var nextWinner = EngineerRun.SelectDefaultWinnerIndex(results);
        return inner.WithUpdatedInstances(results, nextWinner).Advance();
    }

    private async Task<StepResult<EngineerRun>> LiveVerifyStepAsync(EngineerRun inner, CancellationToken ct)
    {
        if (SkippedByPolicy(EngineerVerificationPolicy.LiveVerifyGate, inner) is { } skipped)
        {
            return skipped;
        }

        var verifier = liveVerifier;
        if (verifier is ILiveEnvironment { Configured: false })
        {
            // Nothing is configured to check against on this installation. The run records that, which is neither a pass nor a
            // person's skip, and goes on to the approval, where the person reads it first. The verifier is not called. A run
            // that was parked here before this rule takes this path at its next recheck or resume.
            return new StepResult<EngineerRun>(
                inner.WithLiveVerifyNotAvailable(),
                Disposition: StepDisposition.Skip,
                Reason: LiveVerifyNotAvailableReason);
        }

        var liveContext = BuildLiveVerificationContext();
        var unchecked_ = 0;
        var liveTasks = inner.Instances.Select(async instance =>
        {
            if (!inner.BuildGatePassed(instance) || instance.Commit is null || instance.Lease is null)
            {
                return instance.WithComputedScore();
            }

            if (instance.Live is { Succeeded: true })
            {
                return instance.WithComputedScore();
            }

            var changedPaths = instance.Commit.ChangedFiles.Select(static f => f.Value).ToArray();
            var instanceLiveContext = liveContext with { CommitSha = instance.Commit.Commit.Value, BrainId = Id.Brain.Value };
            var report = verifier is EngineerLiveVerifier stageVerifier
                ? await stageVerifier.VerifyLiveAsync(instance.Lease.TreePath, inner.Goal, changedPaths, instanceLiveContext, ct).ConfigureAwait(true)
                : await Task.Run(
                    () => verifier.VerifyLiveAsync(instance.Lease.TreePath, inner.Goal, changedPaths, ct),
                    ct).ConfigureAwait(true);
            if (EngineerLiveVerifier.EnvironmentMissing(report))
            {
                // Not checked is not failed: the candidate keeps its state and is checked when there is something to check against.
                Interlocked.Increment(ref unchecked_);
                return instance.WithComputedScore();
            }

            return (instance with
            {
                Live = report,
                Status = report.Succeeded ? "verified" : "failed",
                FailureDetail = report.Succeeded ? null : report.Summary,
            }).WithComputedScore();
        }).ToArray();

        var results = await Task.WhenAll(liveTasks).ConfigureAwait(true);
        var verified = results
            .Where(i => i.Live is { Succeeded: true } && inner.BuildGatePassed(i) && i.Commit is not null)
            .ToArray();

        if (verified.Length == 0 && unchecked_ > 0)
        {
            // No live environment: the gate is neither passed nor failed. The run keeps its worktrees and waits here; a resume
            // of this step, or the end of the wait, runs the check again.
            var reason = string.Create(
                CultureInfo.InvariantCulture,
                $"live-verify waits: there is no live environment to check the change against (the configured one answered that it has no candidate host and no live endpoint). The run checks again in {LiveEnvironmentRecheck.TotalMinutes:0} minutes or when this step is resumed; nothing was skipped.");
            return new StepResult<EngineerRun>(
                inner.WithUpdatedInstances(results, inner.SelectedInstanceIndex),
                Emits: [new FlowStep(Id.ToString(), "live-verify", StepOutcome.Repeated, reason)],
                Disposition: StepDisposition.Repeat,
                Reason: reason,
                Delay: LiveEnvironmentRecheck);
        }

        if (verified.Length == 0)
        {
            var detail = results.Select(static i => i.FailureDetail).FirstOrDefault(static d => !string.IsNullOrWhiteSpace(d))
                ?? "All worktree instances failed live behavioral verification.";
            throw new FlowFailed("live-verify", detail);
        }

        var winningCandidateIndex = EngineerRun.SelectDefaultWinnerIndex(results);
        var updated = inner.WithUpdatedInstances(results, winningCandidateIndex);
        if (updated.SelectedInstance?.Lease is { } winningLease)
        {
            return updated.Advance(new FlowSubject(Id.ToString(), $"{winningLease.RepositoryId}:{winningLease.BranchName}"));
        }

        return updated.Advance();
    }

    private EngineerLiveContext BuildLiveVerificationContext()
    {
        IntoChat.OS.Modules.Apps.Trace.ITraceReader? traceReader = null;
        try
        {
            traceReader = Context.Get<IntoChat.OS.Modules.Apps.Trace.ITraceReader>(
                IntoChat.OS.Modules.Apps.Trace.ITraceReader.Key(Id.Brain.Value));
        }
        catch (InvalidOperationException ex)
        {
            ConsoleLogger.LogDebug(ex, "Live verification ITraceReader skipped in detached flow invocation.");
        }

        IReadOnlyList<(string ScreenName, IScreen Screen)>? screens = null;
        try
        {
            screens =
            [
                ("app.tasks", Context.Get<IScreen>(new NeuronId(Id.Brain, "app.tasks", "default"))),
            ];
        }
        catch (InvalidOperationException ex)
        {
            ConsoleLogger.LogDebug(ex, "Live verification IScreen skipped in headless test host.");
        }

        return new EngineerLiveContext(State.TraceId, traceReader, screens);
    }

    private async Task<StepResult<EngineerRun>> ApprovalGateStepAsync(string step, EngineerRun inner, CancellationToken ct)
    {
        var reviewedInner = await SelfReviewAndRepairWinnerAsync(step, inner, ct).ConfigureAwait(true);
        var winner = reviewedInner.SelectedInstance ?? throw new FlowFailed(step, "No verified candidate instance available.");
        var (planId, expires) = EngineerPipelineStages.PrepareApprovalGate(
            reviewedInner.ToSelectedChange(),
            winner.Commit,
            PlanPrefix,
            EffectiveRunId(reviewedInner),
            Context.Time.GetUtcNow(),
            ApprovalWindow,
            step);

        var nextInner = reviewedInner.WithApprovalPending(planId, expires);
        var changedFiles = winner.Commit?.ChangedFiles.Select(static f => f.Value).ToArray() ?? [];
        var deletedFiles = winner.DeletedFiles ?? [];
        await TryRecordSessionMilestoneOnGrainTurnAsync(
            nextInner,
            deliverables:
            [
                $"Verified commit {winner.Commit?.Commit.Value} on branch {winner.Lease?.BranchName} ({changedFiles.Length} changed file(s))",
                .. (winner.Slices ?? []).Select(static s => $"Slice {s.SliceId} ({s.AssignedAgentKey}): {s.Title}"),
                .. deletedFiles.Select(static d => $"Deleted dead target: {d}"),
            ],
            decisions:
            [
                string.Create(CultureInfo.InvariantCulture, $"Selected candidate w{winner.InstanceIndex + 1} ({winner.EffectiveStrategy}, score={winner.EffectiveScore.TotalScore}) using {reviewedInner.Harness}."),
                $"LocalSelfReview: {winner.SelfReview?.Summary ?? "passed"} (repairs={winner.SelfReviewRepairAttempts}).",
            ],
            openThreads: [$"Human approval pending on confirmation plan {planId}"],
            resolvedThreads: null).ConfigureAwait(true);

        return nextInner.WaitApproval(step, expires);
    }

    private IRoslyn? ResolveSyntaxReviewerOnGrainTurn()
    {
        if (diffReviewer is not null)
        {
            return diffReviewer;
        }

        try
        {
            var roslynId = new NeuronId(Id.Brain, "microsoft.roslyn", PrReviewFlow.SyntaxReviewKey);
            if (Implements<IRoslyn>(roslynId))
            {
                return Context.Get<IRoslyn>(roslynId);
            }
        }
        catch (InvalidOperationException ex)
        {
            ConsoleLogger.LogDebug(ex, "IRoslyn syntax reviewer unavailable in detached EngineerFlow invocation; using static diff audit.");
        }

        return null;
    }

    private async Task<EngineerRun> SelfReviewAndRepairWinnerAsync(string step, EngineerRun inner, CancellationToken ct)
    {
        var winner = inner.SelectedInstance ?? throw new FlowFailed(step, "No verified candidate instance available.");
        var currentCommit = winner.Commit ?? throw new FlowFailed(step, "Cannot run local self-review without a verified CommitSha.");

        var syntaxReviewer = ResolveSyntaxReviewerOnGrainTurn();
        var report = await LocalSelfReview.ReviewUnifiedDiffOrFallback(
            syntaxReviewer,
            currentCommit.HostRenderedDiff,
            ct).ConfigureAwait(true);

        var current = winner;
        var repairRound = current.SelfReviewRepairAttempts;
        var commitAmended = false;

        if (report.HasBlocking && current.Lease is not null)
        {
            var hydratedSnapshot = await HydrateMissionBrainSnapshotAsync(inner, ct).ConfigureAwait(true);
            var run = InstanceRun(inner, RatifiedOrAuto(inner), hydratedSnapshot);
            var ownedPaths = EngineerPipelineStages.OwnedPaths(run.Plan, currentCommit.ChangedFiles.Select(static f => f.Value));
            while (report.HasBlocking && repairRound < MaxSelfReviewRepairRounds)
            {
                ct.ThrowIfCancellationRequested();
                repairRound++;

                var repairGoal = BuildSelfReviewRepairGoalPrompt(inner.Goal, repairRound, report);
                var repairSlice = EngineerPipelineStages.RepairSlice(
                    string.Create(CultureInfo.InvariantCulture, $"self-review-repair-r{repairRound}"),
                    string.Create(CultureInfo.InvariantCulture, $"Local self-review repair round {repairRound}/{MaxSelfReviewRepairRounds}"),
                    string.Create(CultureInfo.InvariantCulture, $"ino.self-review-r{repairRound}"),
                    ownedPaths,
                    repairGoal);
                var repairing = current;
                var (repaired, amended) = await Task.Run(
                    () => EngineerPipelineStages.RepairAsync(run, repairing, repairGoal, repairSlice, ct),
                    ct).ConfigureAwait(true);
                if (amended)
                {
                    commitAmended = true;
                    currentCommit = repaired.Commit!;
                    var updatedBuild = inner.Verification.Runs(EngineerVerificationPolicy.BuildAndTestGate)
                        ? await Task.Run(() => EngineerPipelineStages.VerifyBuildAsync(buildVerifier, repaired, ct), ct).ConfigureAwait(true)
                        : repaired.Build;
                    current = repaired with { Build = updatedBuild, Live = null };
                }

                report = await LocalSelfReview.ReviewUnifiedDiffOrFallback(
                    syntaxReviewer,
                    currentCommit.HostRenderedDiff,
                    ct).ConfigureAwait(true);
            }
        }

        if (report.HasBlocking)
        {
            throw new FlowFailed(
                step,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"LocalSelfReview blocked before approval-gate after {repairRound} repair round(s) ({report.BlockingCount} blocking finding(s)):\n{report.FormatForCard()}"));
        }

        if (inner.Verification.Runs(EngineerVerificationPolicy.BuildAndTestGate)
            && current.Build is { Succeeded: false } failedBuild)
        {
            throw new FlowFailed(
                step,
                $"LocalSelfReview auto-repair broke build-and-test before approval-gate: {failedBuild.Summary}");
        }

        if (commitAmended
            && inner.Verification.Runs(EngineerVerificationPolicy.LiveVerifyGate)
            && !inner.Verification.LiveVerifyNotAvailable
            && current.Lease is { } repairedLease)
        {
            var liveVerifierInstance = liveVerifier;
            if (liveVerifierInstance is ILiveEnvironment { Configured: false })
            {
                inner = inner.WithLiveVerifyNotAvailable();
            }
            else
            {
                var amendedChangedPaths = currentCommit.ChangedFiles.Select(static f => f.Value).ToArray();
                var amendedLiveContext = BuildLiveVerificationContext() with
                {
                    CommitSha = currentCommit.Commit.Value,
                    BrainId = Id.Brain.Value,
                };
                var liveReport = liveVerifierInstance is EngineerLiveVerifier stageVerifier
                    ? await stageVerifier.VerifyLiveAsync(
                        repairedLease.TreePath,
                        inner.Goal,
                        amendedChangedPaths,
                        amendedLiveContext,
                        ct).ConfigureAwait(true)
                    : await Task.Run(
                        () => liveVerifierInstance.VerifyLiveAsync(
                            repairedLease.TreePath,
                            inner.Goal,
                            amendedChangedPaths,
                            ct),
                        ct).ConfigureAwait(true);

                if (EngineerLiveVerifier.EnvironmentMissing(liveReport))
                {
                    throw new FlowFailed(
                        step,
                        "LocalSelfReview auto-repair amended the commit, but no live environment was available to re-verify the amended commit before approval-gate.");
                }

                if (!liveReport.Succeeded)
                {
                    throw new FlowFailed(
                        step,
                        $"LocalSelfReview auto-repair failed post-repair live-verify before approval-gate: {liveReport.Summary}");
                }

                current = current with { Live = liveReport };
            }
        }

        var updatedWinner = (current with
        {
            SelfReview = report,
            SelfReviewRepairAttempts = repairRound,
        }).WithComputedScore();

        var updatedInstances = inner.Instances
            .Select(i => i.InstanceIndex == updatedWinner.InstanceIndex ? updatedWinner : i)
            .ToArray();

        return inner.WithUpdatedInstances(updatedInstances, inner.SelectedInstanceIndex);
    }

    private static string BuildSelfReviewRepairGoalPrompt(string originalGoal, int repairRound, SelfReviewReport report)
    {
        var blocking = report.Findings
            .Where(static f => f.Severity == ReviewSeverity.Blocking)
            .Take(25)
            .Select(static f => string.Create(CultureInfo.InvariantCulture, $"- [{f.RuleId}] ({f.Path}:{f.Line}): {f.Message}"));
        var findingsBlock = string.Join("\n", blocking);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{originalGoal}\n\n[LocalSelfReview Auto-Repair — Round {repairRound}/{MaxSelfReviewRepairRounds}]\nLocalSelfReview found blocking violations in the unified diff before approval-gate:\n{findingsBlock}\nFix every blocking violation (no swallowed exceptions, no framework/host boundary violations, no hardcoded secrets/credentials) inside the worktree.");
    }

    private async Task<StepResult<EngineerRun>> PushStepAsync(EngineerRun inner, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(inner.Publication?.PushedRef))
        {
            return inner.Advance();
        }

        var winner = inner.SelectedInstance ?? throw new FlowFailed("push", "Selected worktree instance is missing.");
        var commit = winner.Commit ?? throw new FlowFailed("push", "Verified CommitSha is missing.");
        var planId = inner.Approval?.PlanId ?? BuildPlanId(EffectiveRunId(inner), commit.Commit.Value);
        var nativeRepository = await TryResolveRepositoryAsync(inner, winner.Lease).ConfigureAwait(true);
        var (approvedBy, pushedCommit, pushedRef) = await EngineerPipelineStages.ExecutePushAsync(
            workTree,
            ConfirmationRequests,
            winner.Lease,
            commit,
            planId,
            inner.EnsureCanPublish,
            ct,
            repository: nativeRepository).ConfigureAwait(true);

        return inner.WithPushed(approvedBy, pushedCommit, pushedRef).Advance();
    }

    private async Task<StepResult<EngineerRun>> PullRequestStepAsync(EngineerRun inner, CancellationToken ct)
    {
        if (inner.Publication?.PullRequestCompleted == true)
        {
            return inner.Advance();
        }

        var winner = inner.SelectedInstance ?? throw new FlowFailed("pr", "Selected worktree instance is missing.");
        var nativeRepository = await TryResolveRepositoryAsync(inner, winner.Lease).ConfigureAwait(true);
        var prUrl = await EngineerPipelineStages.ExecutePullRequestAsync(
            workTree,
            winner.Lease,
            winner.Commit,
            inner.Approval?.ApprovedBy,
            inner.Approval?.PlanId,
            inner.Goal,
            winner.Edit?.Summary,
            winner.Edit?.ModelId,
            new EngineerPullRequestContext(inner.Plan, inner.Instances.Length, winner, inner.RankCandidates(), inner.Verification),
            ct,
            repository: nativeRepository).ConfigureAwait(true);

        return inner.WithPullRequest(prUrl).Advance();
    }

    // Resolves a connected native GitHub IRepository neuron (backed by short-lived GitHub App installation tokens
    // and REST API) so cloud/headless runs push branches and open Draft PRs without requiring a host `gh` CLI.
    // Returns null cleanly for local runs without a configured GitHub connection so WorkTree fallback remains intact.
    private async Task<IRepository?> TryResolveRepositoryAsync(EngineerRun inner, WorkTreeLease? lease)
    {
        if (repository is not null)
        {
            return repository;
        }

        // Local-only / bare-filesystem remotes have no GitHubRepo coordinates; keep them on WorkTree.PushAsync.
        if (string.IsNullOrWhiteSpace(lease?.GitHubRepo))
        {
            return null;
        }

        var candidateKeys = new List<string>(4);
        if (!string.IsNullOrWhiteSpace(inner.Repository?.Value))
        {
            candidateKeys.Add($"connection/github/{inner.Repository.Value.Trim()}");
        }

        var ghRepo = lease.GitHubRepo.Trim();
        candidateKeys.Add($"connection/github/{ghRepo}");
        var slash = ghRepo.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && slash + 1 < ghRepo.Length)
        {
            candidateKeys.Add($"connection/github/{ghRepo[(slash + 1)..]}");
        }

        candidateKeys.Add("connection/github/main");

        foreach (var key in candidateKeys.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var neuronId = new NeuronId(Id.Brain, "github", key);
                if (!Implements<IRepository>(neuronId))
                {
                    continue;
                }

                var candidate = Context.Get<IRepository>(neuronId);
                var view = await candidate.Read().ConfigureAwait(true);
                if (!view.Connected)
                {
                    continue;
                }

                // Never push to a mismatched repository connection (especially the shared "main" fallback).
                if (!string.IsNullOrWhiteSpace(view.Repository))
                {
                    if (!string.Equals(view.Repository.Trim(), ghRepo, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                else if (string.Equals(key, "connection/github/main", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return candidate;
            }
            catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or NotSupportedException)
            {
                ConsoleLogger.LogDebug(ex, "Skipping unavailable GitHub IRepository candidate '{Key}'.", key);
            }
        }

        return null;
    }

    private async Task<StepResult<EngineerRun>> CleanStepAsync(EngineerRun inner, CancellationToken ct)
    {
        if (inner.Publication?.Cleaned == true)
        {
            return inner.Advance();
        }

        var activeLeases = inner.Instances.Select(static i => i.Lease).OfType<WorkTreeLease>().ToArray();
        await EngineerPipelineStages.ExecuteCleanupAsync(workTree, activeLeases, ct).ConfigureAwait(true);
        var cleaned = inner.WithCleaned();

        var pushedRef = cleaned.Publication?.PushedRef ?? "origin";
        var prPart = !string.IsNullOrWhiteSpace(cleaned.Publication?.PullRequestUrl)
            ? $" · Draft PR {cleaned.Publication!.PullRequestUrl}"
            : string.Empty;
        await TryRecordSessionMilestoneOnGrainTurnAsync(
            cleaned,
            deliverables: [$"Published {pushedRef}{prPart} and cleaned {activeLeases.Length} worktree lease(s)."],
            decisions: [$"Approved by human Person '{cleaned.Approval?.ApprovedBy ?? "owner"}'."],
            openThreads: null,
            resolvedThreads: cleaned.Approval?.PlanId is { Length: > 0 } pid ? [pid] : null).ConfigureAwait(true);

        return cleaned.Advance();
    }

    private string EffectiveRunId(EngineerRun inner)
        => EngineerPipelineStages.ResolveEffectiveRunId(inner.RunId, () => Id.Key);
}
