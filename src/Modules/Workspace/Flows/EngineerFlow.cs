using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Log;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Flows.Rules;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.Logging;
using IntoChat.OS.Host.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

/// <summary>
/// One engineering run (<c>flow.engineer</c>) across 1..N isolated worktrees, worked by the Engineer specialist on the shared agent
/// engine. <c>work</c> drafts the plan (a person may have to ratify it), prepares the worktrees and seats <c>@engineer</c> on one
/// conversation per candidate, one after another; the seats work through the run's workbench, whose rules are the gates.
/// <c>approval-gate</c> asks a person to approve the best-ranked ready candidate's commit, bound to its SHA; <c>publish</c> pushes,
/// opens the draft PR and cleans the worktrees once that exact commit is approved.
/// </summary>
[DigitalBrain.Neurons.Neuron(Alias)]
// The collaborators the host must provide come first. The optional ones are brain context a host may inject; without
// them the flow asks the brain's own neurons on its turn.
internal sealed partial class EngineerFlow(
    IWorkTree workTree,
    IEngineerPlanner planner,
    WorkspaceSandboxRouter sandboxes,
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
    IRoslyn? diffReviewer = null,
    IModelRoleClients? modelRoles = null,
    EngineerSpecialistOptions? specialistOptions = null,
    AgentStepOptions? agentOptions = null,
    DigitalBrain.Access.EdgeAuthority? edge = null,
    IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient? identity = null) : Flow<EngineerRun>, IFlowStarter, IEngineerFlow
{
    public const string Alias = IEngineerRuns.EngineerFlow;
    public const string ConfirmationKind = "engineer.publish";
    public const int MaxBuildRepairRounds = 3;
    public const int MaxSelfReviewRepairRounds = 3;
    public const string Work = "work";
    public const string ApprovalGate = "approval-gate";
    public const string PublishStep = "publish";
    public const string FrontierEscalationPhase = "frontier-escalation";
    private const string PlanPrefix = "app:engineer";
    private const string SeatId = "engineer";

    public static readonly TimeSpan ApprovalWindow = EngineerRunPorts.DefaultApprovalWindow;

    // How long a run whose candidate found no live environment waits on work before its seat is told to verify live again.
    public static readonly TimeSpan LiveEnvironmentRecheck = TimeSpan.FromMinutes(30);

    public const string LiveRecheckReminder = "engineer-live-recheck";

    public const string LiveVerifyNotAvailableReason =
        "live-verify not available: no live environment is configured on this installation (no candidate verifier and no live endpoint), so the change was NOT live-verified; build-and-test still gated it and a person still approves it.";

    public static readonly string[] Names = [Work, ApprovalGate, PublishStep];

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly ILogger ConsoleLogger = OsConsoleLog.For<EngineerFlow>();

    private EngineerSpecialistOptions Options => specialistOptions ?? new EngineerSpecialistOptions();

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

        if (caller?.For is { } person)
        {
            run = run.WithActsFor(person);
        }

        await Start(title, owner, parentFlowId, run).ConfigureAwait(true);
    }

    public Task<FlowHead> Head() => Task.FromResult(new FlowHead(
        [.. Names],
        State.Owner,
        State.TraceId,
        State.ParentFlowId,
        State.Started,
        JsonSerializer.Serialize(State.Inner, Json),
        State.Title,
        State.Status,
        [.. State.Done],
        State.Ended,
        null));

    // A run stored under the nine-stage pipeline is mapped onto work/approval-gate/publish before anything else runs.
    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (EngineerStepMapping.Map(State) is { } mapped)
        {
            await Save(mapped, new FlowStep(Id.ToString(), mapped.Current ?? mapped.Waiting?.Step ?? Work, StepOutcome.Started, EngineerStepMapping.Note)).ConfigureAwait(true);
        }

        // Only seats that exist are listened to; a run that has seated nobody needs no conversation neuron (SayToSeat wires a new one).
        for (var candidate = 0; candidate < State.Inner.SeatRunIds.Length; candidate++)
        {
            if (State.Inner.SeatRunIds[candidate].Length > 0)
            {
                await Context.Wires.Ensure<ConversationChanged>(SeatNeuron(candidate)).ConfigureAwait(true);
            }
        }

        await base.OnActivate(cancellationToken).ConfigureAwait(true);
    }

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
        // A run waiting for this ratification now waits for its seats: the note already shows that wait, not the ratification's.
        var ratifyNote = string.Create(CultureInfo.InvariantCulture, $"Ratified plan ({effectiveSlices.Length} slice(s), {effectiveCleanup.Length} cleanup target(s)).");
        var seatsAhead = State is { Status: FlowStatus.Waiting, Waiting: { Step: Work, Reason: WaitReason.External } ratifyWait }
            ? ratifyWait with { ConfirmationPlanId = $"engineer:seats:{EffectiveRunId(nextInner)}" }
            : null;
        await Save(
            seatsAhead is null ? State with { Inner = nextInner } : State with { Inner = nextInner, Waiting = seatsAhead },
            WorkNote(ratifyNote, seatsAhead)).ConfigureAwait(true);

        // A run waiting for the ratification now has its plan: the worktrees are prepared and the first seat is said the goal; a
        // seat that already worked is told to continue.
        if (State is { Status: FlowStatus.Waiting, Waiting: { Step: Work, Reason: WaitReason.External } waiting })
        {
            var prepared = await PrepareWorktreesAsync(State.Inner, CancellationToken.None).ConfigureAwait(true);
            var seated = prepared.SeatRunIds.Length == 0
                ? await SayToSeat(prepared, 0, await GoalPromptAsync(prepared, 0, CancellationToken.None).ConfigureAwait(true)).ConfigureAwait(true)
                : await SayToSeat(prepared, prepared.SeatRunIds.Length - 1, "The plan was ratified by a person. Continue the work.").ConfigureAwait(true);
            var seatsWait = waiting with { ConfirmationPlanId = $"engineer:seats:{EffectiveRunId(seated)}" };
            await Save(
                State with { Inner = seated, Waiting = seatsWait },
                [new FlowSubject(Id.ToString(), SubjectOf(seated)), .. WorkNote("The plan is ratified; @engineer is working.", seatsWait)]).ConfigureAwait(true);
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

        if (State is { Status: FlowStatus.Waiting, Waiting: { Step: ApprovalGate, Reason: WaitReason.Approval } waiting })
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

            EngineerRunPorts.EnsureCardAcceptsDiff(
                nextInner.ToSelectedChange,
                verifiedCommit,
                ApprovalGate);

            var now = Context.Time.GetUtcNow();
            var expires = waiting.Expires ?? now.Add(ApprovalWindow);
            var runId = EffectiveRunId(nextInner);
            var basePlanId = BuildPlanId(runId, verifiedCommit.Commit.Value);
            var requests = ConfirmationRequests;
            var existingOutcome = await requests.Outcome(basePlanId).ConfigureAwait(true);

            var newPlanId = existingOutcome is null && !string.Equals(basePlanId, previousPlanId, StringComparison.Ordinal)
                ? basePlanId
                : EngineerRunPorts.BuildPlanId(
                    string.Create(CultureInfo.InvariantCulture, $"{PlanPrefix}:r{Math.Max(1, nextInner.ApprovalRevision)}"),
                    runId,
                    verifiedCommit.Commit.Value);

            nextInner = nextInner.WithApprovalPending(newPlanId, expires);
            var nextWaiting = waiting with { ConfirmationPlanId = newPlanId, Expires = expires };
            var signals = new List<Signal>
            {
                new FlowWaiting(Id.ToString(), ApprovalGate, WaitReason.Approval, newPlanId),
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
            var remintedPlan = PlanFor(ApprovalGate, nextInner) with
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
            : new FlowStep(Id.ToString(), State.Current ?? Work, StepOutcome.Started, string.Create(CultureInfo.InvariantCulture, $"Selected candidate w{candidateIndex + 1}."));

        await Save(State with { Inner = nextInner }, updateSignal).ConfigureAwait(true);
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

        var plan = EngineerRunPorts.BuildConfirmationPlan(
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
        => EngineerBrainContext.HydrateBrainContextAsync(
            Id.Brain,
            inner.Repository?.Value ?? "os",
            inner.Goal,
            ResolveWorkingMemoryOnGrainTurn(),
            ResolveUiIntrospectorOnGrainTurn(),
            knowledgeStore ?? OwnNeuron<IKnowledgeStore>(new NeuronId(Id.Brain, "ai.knowledge-store", EngineerBrainContext.KnowledgeStoreKey)),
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

        await EngineerBrainContext.RecordMilestoneBestEffortAsync(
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

    protected override async Task<StepResult<EngineerRun>> Run(string step, EngineerRun inner, CancellationToken ct)
    {
        try
        {
            return step switch
            {
                Work => await WorkStepAsync(inner, ct).ConfigureAwait(true),
                ApprovalGate => await ApprovalGateStepAsync(inner).ConfigureAwait(true),
                PublishStep => await PublishStepAsync(inner, ct).ConfigureAwait(true),
                _ => throw new FlowFailed(step, $"Unknown EngineerFlow step '{step}'."),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !Context.Interrupts(ex))
        {
            var activeLeases = inner.Instances
                .Select(static i => i.Lease)
                .OfType<WorkTreeLease>()
                .ToArray();
            await EngineerRunPorts.CleanupFailedLeasesBestEffortAsync(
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

    public static string BuildPlanId(string runId, string commitSha)
        => EngineerRunPorts.BuildPlanId(PlanPrefix, runId, commitSha);

    // work: the plan, a person's ratification when the run asks for one, the worktrees, then the first candidate's seat. The step
    // waits until every seat's run has ended (OnConversationChanged); the seats do the work through the workbench.
    private async Task<StepResult<EngineerRun>> WorkStepAsync(EngineerRun inner, CancellationToken ct)
    {
        if (inner.Repository is null)
        {
            throw new FlowFailed(Work, "Repository id is required.");
        }

        if (string.IsNullOrWhiteSpace(inner.Goal))
        {
            throw new FlowFailed(Work, "Goal description is required.");
        }

        var planned = await DraftPlanAsync(inner, ct).ConfigureAwait(true);
        if (planned.RequirePlanRatification && planned.RatifiedPlan is not { Ratified: true })
        {
            return new StepResult<EngineerRun>(
                planned,
                new Waiting(Work, WaitReason.External, null, $"plan:ratify:{EffectiveRunId(planned)}"),
                Disposition: StepDisposition.Wait);
        }

        var prepared = await PrepareWorktreesAsync(planned, ct).ConfigureAwait(true);
        var candidate = NextUnseated(prepared) ?? Math.Max(0, prepared.SeatRunIds.Length - 1);
        var prompt = prepared.SeatRunIds.Length > candidate && prepared.SeatRunIds[candidate].Length > 0
            ? "Continue the work on this run where it stands."
            : await GoalPromptAsync(prepared, candidate, ct).ConfigureAwait(true);
        var seated = await SayToSeat(prepared, candidate, prompt).ConfigureAwait(true);
        return new StepResult<EngineerRun>(
            seated,
            new Waiting(Work, WaitReason.External, null, $"engineer:seats:{EffectiveRunId(seated)}"),
            [new FlowSubject(Id.ToString(), SubjectOf(seated))],
            Disposition: StepDisposition.Wait);
    }

    private async Task<EngineerRun> DraftPlanAsync(EngineerRun inner, CancellationToken ct)
    {
        var policy = ResolvePolicy(inner.Repository!.Value);
        if (inner.Plan is not null && inner.RatifiedPlan is { Ratified: true } && inner.Plan.Validate(policy.MaxChangedFiles) is null)
        {
            return inner;
        }

        EngineerTaskPlan plan;
        if (inner.Plan is not null && inner.Plan.Validate(policy.MaxChangedFiles) is null)
        {
            plan = inner.Plan;
        }
        else
        {
            var allowed = policy.AllowedExtensions.Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (planner is EngineerPlanner stagePlanner)
            {
                var preHydratedMemory = await stagePlanner.HydrateMemoryBriefAsync(
                    inner.Repository.Value,
                    inner.Goal,
                    Id.Brain,
                    ResolveWorkingMemoryOnGrainTurn(),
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
                    () => planner.PlanAsync(inner.Repository.Value, inner.Goal, allowed, policy.MaxChangedFiles, ct),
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
            throw new FlowFailed(Work, $"{disjointRule.Name}: {disjointRule.Message}");
        }

        var enrichedPlan = plan with
        {
            CleanupTargets = cleanupTargets,
            Slices = slices,
        };
        if (enrichedPlan.Validate(policy.MaxChangedFiles) is { } validationError)
        {
            throw new FlowFailed(Work, validationError);
        }

        var waitsForPerson = inner.RequirePlanRatification && inner.RatifiedPlan is not { Ratified: true };
        var drafted = new RatifiedPlan(
            Goal: inner.Goal,
            ArchitectureSummary: enrichedPlan.ArchitectureSummary,
            CleanupTargets: cleanupTargets,
            Slices: slices,
            Ratified: !waitsForPerson,
            RatifiedBy: waitsForPerson ? null : "auto",
            RatifiedAt: waitsForPerson ? null : Context.Time.GetUtcNow(),
            Harness: inner.Harness,
            CodeGraphDigest: enrichedPlan.CodeGraphDigest);
        return waitsForPerson
            ? inner.WithPlan(enrichedPlan).WithDraftPlan(drafted)
            : inner.WithPlan(enrichedPlan).WithRatifiedPlan(drafted);
    }

    private async Task<EngineerRun> PrepareWorktreesAsync(EngineerRun inner, CancellationToken ct)
    {
        var runId = EffectiveRunId(inner);
        var existingLeases = inner.Instances.Select(static i => i.Lease).OfType<WorkTreeLease>().ToArray();
        var (leases, _) = await EngineerRunPorts.PrepareWorktreesAsync(
            workTree,
            inner.Repository,
            inner.Goal,
            runId,
            inner.InstanceCount,
            inner.RequestedBaseBranch,
            existingLeases,
            Id.ToString(),
            Work,
            ct,
            inner.RequestedBackend).ConfigureAwait(true);
        var hydrated = await HydrateMissionBrainSnapshotAsync(inner, ct).ConfigureAwait(true);
        var leased = inner.WithLeases(runId, leases).WithMatchedProjectBrief(hydrated.MatchedProjectBriefKey);
        return await DeleteCleanupTargetsAsync(leased, ct).ConfigureAwait(true);
    }

    // Before any seat works, each candidate worktree drops the ratified cleanup targets, as the retired harness did before its
    // slices: every path resolves inside the worktree under the change policy (outside it the run fails closed), the deleted and
    // modified files are recorded on the candidate (DeletedFiles, Touched), so its first commit and build carry the deletion.
    // A candidate that already ran its cleanup (DeletedFiles recorded) or committed is left as it is.
    private async Task<EngineerRun> DeleteCleanupTargetsAsync(EngineerRun inner, CancellationToken ct)
    {
        var targets = inner.RatifiedPlan is { Ratified: true } plan ? plan.CleanupTargets ?? [] : [];
        if (targets.Length == 0)
        {
            return inner;
        }

        var orchestrator = new InoCodeOrchestrator(roslyn, ResolvePolicy(inner.Repository?.Value));
        var instances = inner.Instances.ToArray();
        var changed = false;
        for (var i = 0; i < instances.Length; i++)
        {
            var instance = instances[i];
            if (instance.Lease is not { } lease || instance.Commit is not null || instance.DeletedFiles is not null)
            {
                continue;
            }

            var cleanup = await orchestrator.ExecuteCleanupTargetsAsync(lease.TreePath, targets, ct).ConfigureAwait(true);
            instances[i] = instance with
            {
                DeletedFiles = cleanup.DeletedFiles,
                Touched = [.. (instance.Touched ?? []).Union(cleanup.DeletedFiles).Union(cleanup.ModifiedFiles).Order(StringComparer.Ordinal)],
            };
            changed = true;
            if (cleanup.DeletedFiles.Length > 0 || cleanup.ModifiedFiles.Length > 0)
            {
                await Publish(new OperationProgressed(
                    FlowId: Id.ToString(),
                    WorktreeId: lease.EffectiveLeaseId,
                    NodeId: $"{lease.EffectiveLeaseId}:cleanup",
                    SliceId: "cleanup",
                    Harness: inner.Harness,
                    Percent: 100,
                    Phase: "cleanup",
                    Detail: string.Join(" ", cleanup.Summaries))).ConfigureAwait(true);
            }
        }

        return changed ? inner.WithUpdatedInstances(instances, inner.SelectedInstanceIndex) : inner;
    }

    private static int? NextUnseated(EngineerRun inner)
    {
        for (var candidate = 0; candidate < inner.Instances.Length; candidate++)
        {
            if (inner.SeatRunIds.Length <= candidate || inner.SeatRunIds[candidate].Length == 0)
            {
                return candidate;
            }
        }

        return null;
    }

    private NeuronId SeatNeuron(int candidate)
        => new(Id.Brain, agentOptions?.ConversationType ?? AgentStepOptions.DefaultConversationType, EngineerSpecialist.SeatKey(Id.Key, candidate));

    // Seats @engineer on the candidate's conversation and says the prompt; the run the seat starts is recorded for the candidate.
    private async Task<EngineerRun> SayToSeat(EngineerRun inner, int candidate, string prompt, ModelSelection? model = null)
    {
        // The run the seat will work on is saved before it is said anything: the seat's read-only workbench calls interleave with
        // this turn, and must see the worktrees and plan it is told about, not the state this turn started with.
        if (!ReferenceEquals(State.Inner, inner) && State.Inner != inner)
        {
            await Save(State with { Inner = inner }, WorkNote($"Seating @engineer for candidate {candidate}.")).ConfigureAwait(true);
        }

        var seat = SeatNeuron(candidate);
        await Context.Wires.Ensure<ConversationChanged>(seat).ConfigureAwait(true);
        // Every seat turn, whatever entered this neuron (a request, a resume, an activation, a reminder), runs for the run's own
        // person: a caller on behalf of that person, via this flow, so the provenance shows the delegation.
        var onBehalf = await OnBehalfOfOwnerAsync(inner).ConfigureAwait(true);
        using var delegated = edge?.Enter(onBehalf);
        var conversation = Context.Get<IConversation>(seat);
        await conversation.Seat(SeatId, EngineerSpecialist.For(Id.Key, candidate, inner.Instances.Length, model)).ConfigureAwait(true);
        var before = await conversation.Read().ConfigureAwait(true);
        await conversation.Say(prompt).ConfigureAwait(true);
        // The seat's run is the one this Say started: never a run that was there before it (a reseat's earlier run), so the run is
        // not taken for ended because the previous turn ended.
        var priorIds = before.Runs.Select(static r => r.RunId).ToHashSet(StringComparer.Ordinal);
        if (before.Active is { } previous) { priorIds.Add(previous.RunId); }
        var after = await conversation.Read().ConfigureAwait(true);
        var runId = after.Active is { } active && !priorIds.Contains(active.RunId)
            ? active.RunId
            : after.Runs.LastOrDefault(r => !priorIds.Contains(r.RunId))?.RunId;
        return runId is null
            ? throw new InvalidOperationException($"The @engineer seat of candidate {candidate} did not start a run.")
            : inner.WithSeatRun(candidate, runId);
    }

    // The goal as the seat first reads it, with the brain context hydrated for the mission (working memory, the matching project
    // brief, UI state graph, knowledge), as the retired harness gave every slice.
    private async Task<string> GoalPromptAsync(EngineerRun inner, int candidate, CancellationToken ct)
    {
        var hydrated = await HydrateMissionBrainSnapshotAsync(inner, ct).ConfigureAwait(true);
        var goal = GoalPrompt(inner, candidate);
        return string.IsNullOrWhiteSpace(hydrated.CompactContext) ? goal : goal + "\nShared brain context (<3KB):\n" + hydrated.CompactContext;
    }

    // The person the seats act for: the one recorded from the kernel-stamped caller that started the run, or, for a run stored
    // before that was recorded, the brain's verified owner when that owner is the run's kernel-stamped Owner. Nobody else.
    private async Task<DigitalBrain.Access.Caller> OnBehalfOfOwnerAsync(EngineerRun inner)
    {
        var authority = edge ?? throw new UnauthorizedAccessException("No edge authority is hosted here: an engineering run cannot seat @engineer for its person.");
        DigitalBrain.Access.Actor.Person? person = null;
        if (inner.ActsForPrincipal is { Length: > 0 } principal && inner.ActsForAccount is { Length: > 0 } account
            && string.Equals(principal, State.Owner, StringComparison.Ordinal))
        {
            person = new DigitalBrain.Access.Actor.Person(principal, account);
        }
        else if (identity is not null
            && await IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwners.VerifiedOwnerAsync(identity, Id.Brain.Value).ConfigureAwait(true) is { } owner
            && string.Equals(owner.OwnerPrincipalId, State.Owner, StringComparison.Ordinal))
        {
            person = new DigitalBrain.Access.Actor.Person(owner.OwnerPrincipalId, owner.AccountId);
        }

        return person is null
            ? throw new UnauthorizedAccessException($"Engineering run '{Id.Key}' has no person to act for (its owner is '{State.Owner}').")
            : authority.OnBehalfOf(person, Id.Brain, via: Id);
    }

    private static string GoalPrompt(EngineerRun inner, int candidate)
    {
        var (_, label, lens) = EngineerCandidateStrategies.ForCandidate(candidate);
        var slices = string.Join("\n", (inner.RatifiedPlan?.Slices ?? []).Select(static s => $"- {s.SliceId}: {s.Title} ({string.Join(", ", s.OwnedPaths ?? [])})"));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Goal: {inner.Goal}\nStrategy for this candidate ({label}): {lens}\nRatified slices:\n{slices}\nCleanup targets: {string.Join(", ", inner.RatifiedPlan?.CleanupTargets ?? [])}");
    }

    private static string SubjectOf(EngineerRun inner)
        => inner.SelectedInstance?.Lease is { } lease ? $"{lease.RepositoryId}:{lease.BranchName}" : inner.Repository?.Value ?? "os";

    // Each change of a seat's conversation: when the seat said last has ended, the next candidate's seat is said the goal; when
    // every candidate's seat has ended, the work step ends: with a ready candidate it goes on to the approval gate, otherwise a
    // candidate left red is reseated once on the frontier model, and failing that the work ends with why.
    [DigitalBrain.Neurons.On]
    public async Task OnConversationChanged(ConversationChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (State is not { Status: FlowStatus.Waiting, Waiting: { Step: Work, Reason: WaitReason.External } } || State.Inner.SeatRunIds.Length == 0)
        {
            return;
        }

        var inner = State.Inner;
        if (!await SeatsEndedAsync(inner).ConfigureAwait(true))
        {
            return;
        }

        if (NextUnseated(inner) is { } next)
        {
            var seated = await SayToSeat(inner, next, await GoalPromptAsync(inner, next, CancellationToken.None).ConfigureAwait(true)).ConfigureAwait(true);
            await Save(State with { Inner = seated }, WorkNote($"Seated @engineer for candidate {next}.")).ConfigureAwait(true);
            return;
        }

        if (inner.Instances.Any(static i => i.Status == EngineerSpecialist.Ready))
        {
            await Context.Reminders.Stop(LiveRecheckReminder).ConfigureAwait(true);
            await Resume(Work, WaitOutcome.Arrived, EngineerSpecialist.Handle).ConfigureAwait(true);
            return;
        }

        if (inner.Instances.Any(static i => i.LiveEnvironmentMissing))
        {
            // No live environment: neither passed nor failed. The run keeps its worktrees and waits on work; the recheck says to the
            // seat again. The approval gate stays closed until a live pass for the head commit.
            var reason = string.Create(
                CultureInfo.InvariantCulture,
                $"live-verify waits: there is no live environment to check the change against. The run checks again in {LiveEnvironmentRecheck.TotalMinutes:0} minutes; nothing was skipped.");
            await Context.Reminders.Start(LiveRecheckReminder, LiveEnvironmentRecheck, LiveEnvironmentRecheck).ConfigureAwait(true);
            // The wait is shown first, then the step that says why, so whoever sees the reason already sees the wait.
            if (State.Waiting is { } recheckWait)
            {
                await Publish(new FlowWaiting(Id.ToString(), recheckWait.Step, recheckWait.Reason, recheckWait.ConfirmationPlanId)).ConfigureAwait(true);
            }

            await Publish(new FlowStep(Id.ToString(), Work, StepOutcome.Repeated, reason)).ConfigureAwait(true);
            return;
        }

        if (await TryEscalateAsync(inner).ConfigureAwait(true))
        {
            return;
        }

        var detail = inner.Instances.Select(static i => i.FailureDetail).FirstOrDefault(static d => !string.IsNullOrWhiteSpace(d))
            ?? "No candidate was offered for approval: every seat ended before its candidate passed the gates.";
        await Save(State with { Inner = inner.WithWorkFailure(detail) }, WorkNote(detail)).ConfigureAwait(true);
        await Resume(Work, WaitOutcome.Arrived, EngineerSpecialist.Handle).ConfigureAwait(true);
    }

    // The live recheck: every seat has ended and a candidate still waits for a live environment, so its seat is told to verify
    // live again and continue. The reminder stops once no candidate waits or the run left work.
    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (name != LiveRecheckReminder)
        {
            await base.OnReminder(name, cancellationToken).ConfigureAwait(true);
            return;
        }

        var inner = State.Inner;
        var candidate = inner.Instances.FirstOrDefault(static i => i.LiveEnvironmentMissing);
        if (State is not { Status: FlowStatus.Waiting, Waiting: { Step: Work, Reason: WaitReason.External } } || candidate is null)
        {
            await Context.Reminders.Stop(LiveRecheckReminder).ConfigureAwait(true);
            return;
        }

        if (!await SeatsEndedAsync(inner).ConfigureAwait(true))
        {
            return;
        }

        await Context.Reminders.Stop(LiveRecheckReminder).ConfigureAwait(true);
        var resumed = await SayToSeat(
            inner,
            candidate.InstanceIndex,
            $"Live recheck: candidate {candidate.InstanceIndex} found no live environment earlier. Call VerifyLive for candidate {candidate.InstanceIndex} again; when it passes, finish the gates and RequestApproval.").ConfigureAwait(true);
        await Save(
            State with { Inner = resumed },
            WorkNote($"Live recheck: said to the seat of candidate {candidate.InstanceIndex} again.")).ConfigureAwait(true);
    }

    private async Task<bool> SeatsEndedAsync(EngineerRun inner)
    {
        for (var candidate = 0; candidate < inner.SeatRunIds.Length; candidate++)
        {
            var runId = inner.SeatRunIds[candidate];
            if (runId.Length == 0)
            {
                continue;
            }

            var view = await Context.Get<IConversation>(SeatNeuron(candidate)).Read().ConfigureAwait(true);
            var run = view.Runs.LastOrDefault(r => string.Equals(r.RunId, runId, StringComparison.Ordinal));
            if (view.Active is not null || run is null || run.Status == AgentRunStatus.Running)
            {
                return false;
            }
        }

        return true;
    }

    // One reseat on a frontier model for the first candidate left red that was not escalated yet.
    private async Task<bool> TryEscalateAsync(EngineerRun inner)
    {
        if (!Options.EscalateToFrontierOnRepeatedFailure || modelRoles is null)
        {
            return false;
        }

        var candidate = inner.Instances.FirstOrDefault(i =>
            !inner.EscalatedCandidates.Contains(i.InstanceIndex)
            && i.Lease is not null
            && (i.Build is { Succeeded: false }
                || i.Commit is null
                || i.RoslynDiagnostics?.Any(static d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase)) == true));
        if (candidate is null)
        {
            return false;
        }

        string? frontierModel = null;
        try
        {
            using var frontier = await modelRoles.ResolveFrontierAsync(Id.Brain, ModelRole.Think, requiresTools: true).ConfigureAwait(true);
            frontierModel = frontier?.Model.Model;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ConsoleLogger.LogSwallowed(ex, "frontier model resolution failed; keeping the local outcome");
        }

        if (string.IsNullOrWhiteSpace(frontierModel))
        {
            return false;
        }

        var escalated = await SayToSeat(
            inner.WithEscalated(candidate.InstanceIndex),
            candidate.InstanceIndex,
            $"Your earlier turns left this candidate red ({candidate.FailureDetail ?? candidate.Build?.Summary ?? "no passing commit"}). You now run on the frontier model; fix it and ask for approval.",
            new ModelSelection(frontierModel)).ConfigureAwait(true);
        await Save(
            State with { Inner = escalated },
            WorkNote($"{FrontierEscalationPhase}: candidate {candidate.InstanceIndex} reseated on frontier model '{frontierModel}'.")).ConfigureAwait(true);
        return true;
    }

    // approval-gate: the best-ranked ready candidate whose head commit passes every gate is offered to a person, bound to its SHA.
    private async Task<StepResult<EngineerRun>> ApprovalGateStepAsync(EngineerRun inner)
    {
        if (inner.WorkFailure is { } failure)
        {
            throw new FlowFailed(Work, failure);
        }

        var ready = inner.Instances
            .Where(i => i.Status == EngineerSpecialist.Ready && GateRefusal(inner, i) is null)
            .ToArray();
        if (ready.Length == 0)
        {
            var refusal = inner.Instances.Select(i => GateRefusal(inner, i)).FirstOrDefault(static r => r is not null);
            throw new FlowFailed(ApprovalGate, refusal ?? "No candidate is ready for approval.");
        }

        var reviewedInner = inner.WithUpdatedInstances(inner.Instances, EngineerRun.SelectDefaultWinnerIndex(ready));
        var winner = reviewedInner.SelectedInstance ?? throw new FlowFailed(ApprovalGate, "No verified candidate instance available.");
        var (planId, expires) = EngineerRunPorts.PrepareApprovalGate(
            reviewedInner.ToSelectedChange(),
            winner.Commit,
            PlanPrefix,
            EffectiveRunId(reviewedInner),
            Context.Time.GetUtcNow(),
            ApprovalWindow,
            ApprovalGate);

        var nextInner = reviewedInner.WithApprovalPending(planId, expires);
        var changedFiles = winner.Commit?.ChangedFiles.Select(static f => f.Value).ToArray() ?? [];
        await TryRecordSessionMilestoneOnGrainTurnAsync(
            nextInner,
            deliverables:
            [
                $"Verified commit {winner.Commit?.Commit.Value} on branch {winner.Lease?.BranchName} ({changedFiles.Length} changed file(s))",
                .. (reviewedInner.RatifiedPlan?.Slices ?? []).Select(static s => $"Slice {s.SliceId} ({s.AssignedAgentKey}): {s.Title}"),
                .. (winner.DeletedFiles ?? []).Select(static d => $"Deleted dead target: {d}"),
            ],
            decisions:
            [
                string.Create(CultureInfo.InvariantCulture, $"Selected candidate w{winner.InstanceIndex + 1} ({winner.EffectiveStrategy}, score={winner.EffectiveScore.TotalScore}) worked by {EngineerSpecialist.Handle}."),
                $"LocalSelfReview: {winner.SelfReview?.Summary ?? "passed"}.",
            ],
            openThreads: [$"Human approval pending on confirmation plan {planId}"],
            resolvedThreads: null).ConfigureAwait(true);

        var subject = new FlowSubject(Id.ToString(), SubjectOf(nextInner));
        // A Paired-PC run stops here: Cloud asks the person and publishes.
        return nextInner.PauseAtApprovalGate
            ? nextInner.WaitExternal(ApprovalGate, planId, subject)
            : nextInner.WaitApproval(ApprovalGate, expires, null, subject);
    }

    // The first gate the candidate's head commit does not pass, or null.
    internal static string? GateRefusal(EngineerRun inner, EngineerInstance instance)
        => DigitalBrain.Rules.Rules.Judge(
            ApprovalGate,
            new CandidateCommitted(instance),
            new BuildPassedForHead(inner, instance),
            new LiveVerifiedForHead(inner, instance),
            new SelfReviewClean(instance)) is { } broken
            ? string.Join("; ", broken.Messages)
            : null;

    // publish: only the commit a person approved, bound to its SHA, is pushed; then the draft PR and the cleanup. Each part is saved
    // as it completes, so a resumed publish never pushes twice.
    private async Task<StepResult<EngineerRun>> PublishStepAsync(EngineerRun inner, CancellationToken ct)
    {
        var winner = inner.SelectedInstance ?? throw new FlowFailed(PublishStep, "Selected worktree instance is missing.");
        var commit = winner.Commit ?? throw new FlowFailed(PublishStep, "Verified CommitSha is missing.");
        var planId = inner.Approval?.PlanId ?? BuildPlanId(EffectiveRunId(inner), commit.Commit.Value);
        var current = inner;

        if (string.IsNullOrWhiteSpace(current.Publication?.PushedRef))
        {
            var outcome = await ConfirmationRequests.Outcome(planId).ConfigureAwait(true);
            if (DigitalBrain.Rules.Rules.Judge(PublishStep, new ApprovedForHeadSha(planId, outcome?.Approved == true, commit.Commit.Value)) is { } refused)
            {
                throw new FlowFailed(PublishStep, string.Join("; ", refused.Messages));
            }

            var nativeRepository = await TryResolveRepositoryAsync(current, winner.Lease).ConfigureAwait(true);
            var (approvedBy, pushedCommit, pushedRef) = await EngineerRunPorts.ExecutePushAsync(
                workTree,
                ConfirmationRequests,
                winner.Lease,
                commit,
                planId,
                current.EnsureCanPublish,
                ct,
                repository: nativeRepository).ConfigureAwait(true);
            current = current.WithPushed(approvedBy, pushedCommit, pushedRef);
            await Save(State with { Inner = current }, new FlowStep(Id.ToString(), PublishStep, StepOutcome.Started, $"Pushed {pushedRef}.")).ConfigureAwait(true);
        }

        if (current.Publication?.PullRequestCompleted != true)
        {
            var nativeRepository = await TryResolveRepositoryAsync(current, winner.Lease).ConfigureAwait(true);
            var prUrl = await EngineerRunPorts.ExecutePullRequestAsync(
                workTree,
                winner.Lease,
                winner.Commit,
                current.Approval?.ApprovedBy,
                current.Approval?.PlanId,
                current.Goal,
                winner.Edit?.Summary,
                winner.Edit?.ModelId,
                new EngineerPullRequestContext(current.Plan, current.Instances.Length, winner, current.RankCandidates(), current.Verification),
                ct,
                repository: nativeRepository).ConfigureAwait(true);
            current = current.WithPullRequest(prUrl);
            await Save(State with { Inner = current }, new FlowStep(Id.ToString(), PublishStep, StepOutcome.Started, prUrl is null ? "No draft PR opened." : $"Draft PR {prUrl}.")).ConfigureAwait(true);
        }

        if (current.Publication?.Cleaned != true)
        {
            var activeLeases = current.Instances.Select(static i => i.Lease).OfType<WorkTreeLease>().ToArray();
            await EngineerRunPorts.ExecuteCleanupAsync(workTree, activeLeases, ct).ConfigureAwait(true);
            current = current.WithCleaned();
            var prPart = !string.IsNullOrWhiteSpace(current.Publication?.PullRequestUrl)
                ? $" · Draft PR {current.Publication!.PullRequestUrl}"
                : string.Empty;
            await TryRecordSessionMilestoneOnGrainTurnAsync(
                current,
                deliverables: [$"Published {current.Publication?.PushedRef ?? "origin"}{prPart} and cleaned {activeLeases.Length} worktree lease(s)."],
                decisions: [$"Approved by human Person '{current.Approval?.ApprovedBy ?? "owner"}'."],
                openThreads: null,
                resolvedThreads: current.Approval?.PlanId is { Length: > 0 } pid ? [pid] : null).ConfigureAwait(true);
        }

        return current.Advance();
    }

    private string EffectiveRunId(EngineerRun inner)
        => EngineerRunPorts.ResolveEffectiveRunId(inner.RunId, () => Id.Key);
}
