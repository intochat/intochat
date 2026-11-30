using DigitalBrain.Flows;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps.Flows.Rules;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;

namespace IntoChat.OS.Modules.Apps.Flows;

// The Engineer specialist's tools on this run. Each call checks the run's gates as rules on the run's own state and delegates to
// exactly one port: the worktree (IWorkTree), the build sandbox (IWorkspaceSandbox), the live verifier (ILiveVerifier), the
// self-review, an external harness, or the person's confirmation (IConfirmationRequests).
internal sealed partial class EngineerFlow : IEngineerWorkbench, IWorktreeEdits
{
    private const int MaxListedFiles = 200;

    // Fired by Abort: every long workbench call observes it beside the call's own token.
    private readonly CancellationTokenSource _abort = new();

    public Task Abort(string reason)
    {
        if (Context.Caller is not { } caller
            || caller.Brain != Id.Brain
            || caller.Actor is not (DigitalBrain.Access.Actor.Person or DigitalBrain.Access.Actor.Kernel or DigitalBrain.Access.Actor.Module)
            || caller is { Actor: DigitalBrain.Access.Actor.Person, Conversation: not null })
        {
            throw new UnauthorizedAccessException("Only a person, the kernel or a module of this brain may abort an engineering run.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        _abort.Cancel();
        return Task.CompletedTask;
    }

    // A run going away (its host stopping, its activation ending) stops its in-flight workbench work too: a build, a live check or
    // an external harness's child process never outlives the run that started it.
    protected override async Task OnDeactivate(DigitalBrain.Neurons.DeactivationCause cause, CancellationToken cancellationToken)
    {
        await _abort.CancelAsync().ConfigureAwait(true);
        await base.OnDeactivate(cause, cancellationToken).ConfigureAwait(true);
    }

    private CancellationTokenSource Abortable(CancellationToken ct) => CancellationTokenSource.CreateLinkedTokenSource(ct, _abort.Token);

    public Task<WorkbenchView> Read(CancellationToken ct = default) => Task.FromResult(View(State.Inner));

    public async Task<WorkbenchView> DraftPlan(string architectureSummary, EngineerTaskSlice[] slices, string[]? cleanupTargets = null, CancellationToken ct = default)
    {
        await CheckWorkbench("DraftPlan").ConfigureAwait(true);
        var inner = State.Inner;
        slices ??= [];
        await Check("DraftPlan", new NoOverlappingFileSlices(slices)).ConfigureAwait(true);
        var policy = ResolvePolicy(inner.Repository?.Value);
        var plan = new EngineerTaskPlan(
            Goal: inner.Goal,
            ArchitectureSummary: architectureSummary ?? string.Empty,
            CriticReview: string.Empty,
            Transcript: [],
            Tasks: [],
            CleanupTargets: MergeCleanupTargets(inner.RequestedCleanupTargets, cleanupTargets, slices, policy.MaxChangedFiles),
            Slices: inner.RequestedSlices is { Length: > 0 } requested ? requested : slices);
        if (plan.Validate(policy.MaxChangedFiles) is { } invalid)
        {
            throw new ArgumentException(invalid, nameof(slices));
        }

        var ratified = new RatifiedPlan(
            Goal: inner.Goal,
            ArchitectureSummary: plan.ArchitectureSummary,
            CleanupTargets: plan.CleanupTargets ?? [],
            Slices: plan.Slices ?? [],
            Ratified: !inner.RequirePlanRatification,
            RatifiedBy: inner.RequirePlanRatification ? null : "auto",
            RatifiedAt: inner.RequirePlanRatification ? null : Context.Time.GetUtcNow(),
            Harness: inner.Harness);
        var next = inner.RequirePlanRatification ? inner.WithPlan(plan).WithDraftPlan(ratified) : inner.WithPlan(plan).WithRatifiedPlan(ratified);
        await Save(State with { Inner = next }, WorkNote($"Drafted plan ({ratified.Slices.Length} slice(s)).")).ConfigureAwait(true);
        return View(next, inner.RequirePlanRatification ? "the plan waits for a person to ratify it" : null);
    }

    public async Task<WorkbenchView> Commit(int candidate, string summary, CancellationToken ct = default)
    {
        var (inner, instance, lease) = await EditableCandidate("Commit", candidate).ConfigureAwait(true);
        await Check("Commit", new WithinRepairBudget("self-review", instance.SelfReviewRepairAttempts, MaxSelfReviewRepairRounds + 1)).ConfigureAwait(true);
        var touched = instance.Touched ?? [];
        var gate = await EngineerRunPorts.GateEditAsync(EditGates(inner), lease.TreePath, touched, instance.DeletedFiles ?? [], ct).ConfigureAwait(true);
        await Check("Commit", new EditPassesGates(gate.Refusal)).ConfigureAwait(true);

        // Edits an external harness made since the last commit are committed under its summary and model, beside the seat's; a
        // committed edit's model starts with the seat's handle, so it is never counted again.
        var harnessEdit = instance.Edit is { } lastEdit && !lastEdit.ModelId.StartsWith(EngineerSpecialist.Handle, StringComparison.Ordinal) ? lastEdit : null;
        summary = harnessEdit is null ? summary : $"{summary} {harnessEdit.Summary}".Trim();
        var editModel = harnessEdit?.ModelId ?? EngineerSpecialist.Handle;
        var message = ChangePolicy.BuildCommitMessage(inner.Goal, summary);
        var committed = instance.Commit is { } head
            ? await workTree.VerifyAndAmendAsync(lease, head.Commit, message, ct).ConfigureAwait(true)
            : await workTree.VerifyAndCommitAsync(lease, message, ct).ConfigureAwait(true);
        var refusal = inner.Repository is { } repository
            ? EngineerRunPorts.CardRefusal(
                metadata => Change.Start(EffectiveRunId(inner), repository, inner.Goal, inner.RequestedBaseBranch)
                    .WithWorkTree(EffectiveRunId(inner), lease)
                    .WithCoderEdit(new CoderEditResult(summary, touched, editModel))
                    .WithCommit(metadata),
                committed)
            : null;
        await Check("Commit", new ChangeCardAccepts(refusal)).ConfigureAwait(true);

        // A new head commit voids every result a gate read for the old one.
        var updated = (instance with
        {
            Edit = new CoderEdit(summary, editModel == EngineerSpecialist.Handle ? editModel : EngineerSpecialist.Handle + "+" + editModel, gate.Touched),
            RoslynDiagnostics = gate.Diagnostics ?? [],
            Commit = committed,
            Build = null,
            Live = null,
            LiveEnvironmentMissing = false,
            SelfReview = null,
            Status = "implemented",
            FailureDetail = null,
        }).WithComputedScore();
        return await SaveCandidate(inner, updated, $"Committed {committed.Commit.Value} on candidate {candidate}.").ConfigureAwait(true);
    }

    public async Task<WorkbenchView> Build(int candidate, CancellationToken ct = default)
    {
        var (inner, instance, _) = await CommittedCandidate("Build", candidate).ConfigureAwait(true);
        if (!inner.Verification.Runs(EngineerVerificationPolicy.BuildAndTestGate))
        {
            return View(inner, $"build-and-test was switched off by {inner.Verification.SkippedBy ?? "the starter"}; it does not run");
        }

        await Check("Build", new WithinRepairBudget("build", instance.FailedBuilds, MaxBuildRepairRounds + 1)).ConfigureAwait(true);
        using var abortable = Abortable(ct);
        var report = await EngineerRunPorts.VerifyBuildAsync(sandboxes, instance, abortable.Token).ConfigureAwait(true);
        var updated = (instance with
        {
            FailedBuilds = report.Succeeded ? instance.FailedBuilds : instance.FailedBuilds + 1,
            Build = report,
            Status = report.Succeeded ? "built" : "failed",
            FailureDetail = report.Succeeded ? null : report.Summary,
        }).WithComputedScore();
        return await SaveCandidate(inner, updated, $"Build {(report.Succeeded ? "passed" : "failed")} on candidate {candidate}.").ConfigureAwait(true);
    }

    public async Task<WorkbenchView> VerifyLive(int candidate, CancellationToken ct = default)
    {
        var (inner, instance, lease) = await CommittedCandidate("VerifyLive", candidate).ConfigureAwait(true);
        if (!inner.Verification.Runs(EngineerVerificationPolicy.LiveVerifyGate))
        {
            return View(inner, $"live-verify was switched off by {inner.Verification.SkippedBy ?? "the starter"}; it does not run");
        }

        if (liveVerifier is ILiveEnvironment { Configured: false })
        {
            // Not configured is an outcome, not a missing environment: nothing will come to recheck against.
            var notAvailable = inner.WithLiveVerifyNotAvailable();
            notAvailable = notAvailable.WithUpdatedInstances(
                [.. notAvailable.Instances.Select(i => i.InstanceIndex == instance.InstanceIndex ? i with { LiveEnvironmentMissing = false } : i)],
                notAvailable.SelectedInstanceIndex);
            await Save(State with { Inner = notAvailable }, WorkNote(LiveVerifyNotAvailableReason)).ConfigureAwait(true);
            return View(notAvailable, LiveVerifyNotAvailableReason);
        }

        var changed = instance.Commit!.ChangedFiles.Select(static f => f.Value).ToArray();
        using var abortable = Abortable(ct);
        var report = await liveVerifier.VerifyLiveAsync(LiveRequest(lease.TreePath, inner.Goal, changed, instance.Commit.Commit.Value), abortable.Token).ConfigureAwait(true);
        if (EngineerLiveVerifier.EnvironmentMissing(report))
        {
            // Not checked is not failed and not passed: the candidate records that it waits for a live environment, the approval
            // gate stays closed, and when the seats end the run waits on work and says to this seat again at the recheck.
            var waiting = instance with { LiveEnvironmentMissing = true, Live = null };
            return await SaveCandidate(inner, waiting, $"live-verify waits on candidate {candidate}: there is no live environment to check against; the run checks again in {LiveEnvironmentRecheck.TotalMinutes:0} minutes.").ConfigureAwait(true);
        }

        var updated = (instance with
        {
            LiveEnvironmentMissing = false,
            Live = report,
            Status = report.Succeeded ? "verified" : "failed",
            FailureDetail = report.Succeeded ? null : report.Summary,
        }).WithComputedScore();
        return await SaveCandidate(inner, updated, $"Live verification {(report.Succeeded ? "passed" : "failed")} on candidate {candidate}.").ConfigureAwait(true);
    }

    public async Task<WorkbenchView> SelfReview(int candidate, CancellationToken ct = default)
    {
        var (inner, instance, _) = await CommittedCandidate("SelfReview", candidate).ConfigureAwait(true);
        var report = await LocalSelfReview.ReviewUnifiedDiffOrFallback(ResolveSyntaxReviewerOnGrainTurn(), instance.Commit!.HostRenderedDiff, ct).ConfigureAwait(true);
        var updated = (instance with
        {
            SelfReview = report,
            SelfReviewRepairAttempts = report.HasBlocking ? instance.SelfReviewRepairAttempts + 1 : instance.SelfReviewRepairAttempts,
            FailureDetail = report.HasBlocking ? $"LocalSelfReview blocked ({report.BlockingCount} blocking finding(s)): {report.FormatForCard()}" : instance.FailureDetail,
        }).WithComputedScore();
        return await SaveCandidate(inner, updated, $"Self-review {report.Summary} on candidate {candidate}.").ConfigureAwait(true);
    }

    public async Task<WorkbenchView> RunExternalHarness(int candidate, string sliceId, CancellationToken ct = default)
    {
        var (inner, instance, lease) = await EditableCandidate("RunExternalHarness", candidate).ConfigureAwait(true);
        var plan = RatifiedOrAuto(inner);
        var slice = plan.Slices.FirstOrDefault(s => string.Equals(s.SliceId, sliceId, StringComparison.Ordinal))
            ?? throw new ArgumentException($"Slice '{sliceId}' is not in the ratified plan.", nameof(sliceId));
        var harness = harnesses.For(inner.Harness);
        var hydrated = await HydrateMissionBrainSnapshotAsync(inner, ct).ConfigureAwait(true);
        var run = InstanceRun(inner, plan with { Slices = [slice] }, hydrated);
        using var abortable = Abortable(ct);
        var result = await harness.ExecuteAsync(EngineerRunPorts.HarnessRequest(run, instance, lease, HarnessGoal(inner.Goal, instance), run.Plan), PublishProgressLive(), abortable.Token).ConfigureAwait(true);
        var updated = instance with
        {
            // What the external agent did and who it was, so the commit and the change card carry it.
            Edit = new CoderEdit(result.Summary, result.ModelId, [.. result.TouchedFiles.Select(static f => RepoPath.TryParse(f, out var parsed) ? parsed : null).OfType<RepoPath>()]),
            Touched = [.. (instance.Touched ?? []).Union(result.TouchedFiles, StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            DeletedFiles = [.. (instance.DeletedFiles ?? []).Union(result.DeletedFiles, StringComparer.Ordinal)],
            FailureDetail = result.Succeeded ? null : result.FailureDetail ?? "The external harness failed.",
        };
        return await SaveCandidate(inner, updated, $"External harness {inner.Harness} ran slice '{sliceId}' on candidate {candidate}.").ConfigureAwait(true);
    }

    public async Task<WorkbenchView> RequestApproval(int candidate, CancellationToken ct = default)
    {
        var (inner, instance, _) = await CommittedCandidate("RequestApproval", candidate).ConfigureAwait(true);
        await Check(
            "RequestApproval",
            new BuildPassedForHead(inner, instance),
            new LiveVerifiedForHead(inner, instance),
            new SelfReviewClean(instance)).ConfigureAwait(true);

        // The candidate is offered to a person when the seats have ended: the approval gate asks for the best-ranked ready one.
        // As the retired harness reported its slices: a candidate offered for approval completed every ratified slice.
        var slices = (RatifiedOrAuto(inner).Slices ?? [])
            .Select(static s => s with { Status = "completed", Percent = 100 })
            .ToArray();
        var ready = (instance with
        {
            Status = EngineerSpecialist.Ready,
            FailureDetail = null,
            Slices = slices,
            CompletedTaskIds = [.. slices.Select(static s => s.SliceId).Order(StringComparer.Ordinal)],
        }).WithComputedScore();
        return await SaveCandidate(inner, ready, $"Candidate {candidate} is ready for approval at commit {instance.Commit!.Commit.Value}; a person is asked when the turn ends.").ConfigureAwait(true);
    }

    public async Task<string> ListFiles(int candidate, string? directory = null, string? filter = null, CancellationToken ct = default)
    {
        var (_, _, lease) = await ReadableCandidate("ListFiles", candidate).ConfigureAwait(true);
        return await Confine("ListFiles", () => Task.FromResult(Confined(State.Inner, State.Inner.Instances[candidate], lease).ListFiles(directory, filter, MaxListedFiles))).ConfigureAwait(true);
    }

    public async Task<string> ReadFile(int candidate, string path, CancellationToken ct = default)
    {
        var (inner, instance, lease) = await ReadableCandidate("ReadFile", candidate).ConfigureAwait(true);
        return await Confine("ReadFile", () => Confined(inner, instance, lease).ReadFileAsync(path, ct)).ConfigureAwait(true);
    }

    public Task<string> WriteFile(int candidate, string path, string content, CancellationToken ct = default)
        => Edit("WriteFile", candidate, sandbox => sandbox.WriteFileAsync(path, content, ct));

    public Task<string> ReplaceInFile(int candidate, string path, string oldText, string newText, CancellationToken ct = default)
        => Edit("ReplaceInFile", candidate, sandbox => sandbox.ReplaceInFileAsync(path, oldText, newText, ct));

    public async Task<string> RoslynSymbols(int candidate, string? filter = null, CancellationToken ct = default)
    {
        var (inner, instance, lease) = await ReadableCandidate("RoslynSymbols", candidate).ConfigureAwait(true);
        return await Confine("RoslynSymbols", () => Confined(inner, instance, lease).InspectRoslynSymbolsAsync(filter, ct)).ConfigureAwait(true);
    }

    public async Task<string> RoslynDiagnostics(int candidate, string? path = null, CancellationToken ct = default)
    {
        var (inner, instance, lease) = await ReadableCandidate("RoslynDiagnostics", candidate).ConfigureAwait(true);
        return await Confine("RoslynDiagnostics", () => Confined(inner, instance, lease).InspectRoslynDiagnosticsAsync(path, ct)).ConfigureAwait(true);
    }

    public Task<string> RoslynBatchEdit(int candidate, WorkbenchCSharpEdit[] edits, CancellationToken ct = default)
        => Edit("RoslynBatchEdit", candidate, sandbox => sandbox.ApplyRoslynBatchEditAsync(
            [.. (edits ?? []).Select(static e => new RoslynBatchEditArg(e.Kind, e.Path, e.TypeName, e.MemberName, e.NamespaceName, e.Source, e.TypeKind, e.BaseTypes))],
            ct));

    // An external harness reads only its goal: after a red build it is the goal with what the build reported, so it repairs that.
    private static string HarnessGoal(string goal, EngineerInstance instance)
    {
        if (instance.Build is not { Succeeded: false } failed)
        {
            return goal;
        }

        var diagnostics = failed.Diagnostics is { Length: > 0 }
            ? string.Join(Environment.NewLine, failed.Diagnostics.Take(25).Select(static d => $"- {d}"))
            : $"- {failed.Summary}";
        return string.Join(
            Environment.NewLine,
            goal,
            string.Empty,
            $"[Build & Test Repair: build {instance.FailedBuilds} of at most {MaxBuildRepairRounds + 1} failed]",
            $"The last build and test verification failed: {failed.Summary}",
            "Diagnostics:",
            diagnostics,
            "Fix every reported compiler error and failing test inside the worktree.");
    }

    // The seats of this run: one conversation per candidate. A call on one candidate is that candidate's seat's alone, so no seat
    // reaches another candidate's worktree or gates.
    private string[] Seats(EngineerRun inner, int? candidate = null)
        => candidate is { } own
            ? [EngineerSpecialist.SeatConversation(Id.Brain, Id.Key, own)]
            : [.. Enumerable.Range(0, Math.Max(1, Math.Max(inner.InstanceCount, inner.Instances.Length))).Select(i => EngineerSpecialist.SeatConversation(Id.Brain, Id.Key, i))];

    private Task CheckWorkbench(string operation, int? candidate = null)
        => Check(operation, new RunOwnConversationCalls(Context.Caller, Seats(State.Inner, candidate)), new RunNotOver(State.IsOver || _abort.IsCancellationRequested));

    private async Task<(EngineerRun Inner, EngineerInstance Instance, WorkTreeLease Lease)> ReadableCandidate(string operation, int candidate)
    {
        await CheckWorkbench(operation, candidate).ConfigureAwait(true);
        var inner = State.Inner;
        await Check(operation, new CandidateHasWorktree(inner, candidate)).ConfigureAwait(true);
        var instance = inner.Instances[candidate];
        return (inner, instance, instance.Lease!);
    }

    private async Task<(EngineerRun Inner, EngineerInstance Instance, WorkTreeLease Lease)> EditableCandidate(string operation, int candidate)
    {
        var candidateState = await ReadableCandidate(operation, candidate).ConfigureAwait(true);
        await Check(operation, new PlanRatified(candidateState.Inner)).ConfigureAwait(true);
        return candidateState;
    }

    private async Task<(EngineerRun Inner, EngineerInstance Instance, WorkTreeLease Lease)> CommittedCandidate(string operation, int candidate)
    {
        var candidateState = await EditableCandidate(operation, candidate).ConfigureAwait(true);
        await Check(operation, new CandidateCommitted(candidateState.Instance)).ConfigureAwait(true);
        return candidateState;
    }

    private async Task<string> Edit(string operation, int candidate, Func<ConfinedWorkTreeSandbox, Task<string>> edit)
    {
        var (inner, instance, lease) = await EditableCandidate(operation, candidate).ConfigureAwait(true);
        var sandbox = Confined(inner, instance, lease);
        var result = await Confine(operation, () => edit(sandbox)).ConfigureAwait(true);
        var touched = sandbox.TouchedFiles.ToArray();
        if (!touched.SequenceEqual(instance.Touched ?? [], StringComparer.Ordinal))
        {
            await SaveCandidate(State.Inner, State.Inner.Instances[candidate] with { Touched = touched }, null).ConfigureAwait(true);
        }

        return result;
    }

    // The worktree's confinement (traversal, .git, instruction files, change policy, changed-file budget, slice ownership) and a
    // path the model named that is not there refuse the call as a rule: the model reads why, nothing changed, the seat keeps its
    // turn. Any other failure is not a refusal and propagates.
    private async Task<T> Confine<T>(string operation, Func<Task<T>> call)
    {
        string? refusal;
        try
        {
            return await call().ConfigureAwait(true);
        }
        catch (System.Security.SecurityException error)
        {
            refusal = error.Message;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            refusal = error.Message;
        }

        await Check(operation, new EditStaysConfined(refusal)).ConfigureAwait(true);
        throw new InvalidOperationException(refusal);
    }

    private ConfinedWorkTreeSandbox Confined(EngineerRun inner, EngineerInstance instance, WorkTreeLease lease)
    {
        var policy = ResolvePolicy(inner.Repository?.Value);
        var plan = RatifiedOrAuto(inner);
        string[] owned = [.. EngineerRunPorts.OwnedPaths(plan, plan.CleanupTargets ?? [])];
        return new ConfinedWorkTreeSandbox(
            lease.TreePath,
            policy,
            roslyn,
            owned.Length > 0 ? owned : null,
            new InoCodeOrchestrator(roslyn, policy),
            instance.Touched);
    }

    // What the live verifier reads beyond the change: the commit, the brain, the run's trace and, where this host has them, the
    // trace reader and the screens it audits.
    private LiveVerificationRequest LiveRequest(string treePath, string goal, string[] changed, string commitSha)
    {
        IntoChat.OS.Modules.Apps.Trace.ITraceReader? traceReader = null;
        IReadOnlyList<(string ScreenName, DigitalBrain.IScreen Screen)>? screens = null;
        var traceReaderId = IntoChat.OS.Modules.Apps.Trace.ITraceReader.Key(Id.Brain.Value);
        if (Implements<IntoChat.OS.Modules.Apps.Trace.ITraceReader>(traceReaderId))
        {
            traceReader = Context.Get<IntoChat.OS.Modules.Apps.Trace.ITraceReader>(traceReaderId);
        }

        var tasksScreen = new DigitalBrain.NeuronId(Id.Brain, "app.tasks", "default");
        if (Implements<DigitalBrain.IScreen>(tasksScreen))
        {
            screens = [("app.tasks", Context.Get<DigitalBrain.IScreen>(tasksScreen))];
        }

        return new LiveVerificationRequest(treePath, goal, changed, commitSha, Id.Brain.Value, State.TraceId, traceReader, screens);
    }

    private EngineerEditGates EditGates(EngineerRun inner)
        => new(roslyn, ResolveUiIntrospectorOnGrainTurn(), ResolvePolicy(inner.Repository?.Value));

    private async Task<WorkbenchView> SaveCandidate(EngineerRun inner, EngineerInstance updated, string? note)
    {
        var instances = inner.Instances.Select(i => i.InstanceIndex == updated.InstanceIndex ? updated : i).ToArray();
        var next = inner.WithUpdatedInstances(instances, inner.SelectedInstanceIndex);
        await Save(State with { Inner = next }, WorkNote(note ?? $"Edited worktree files on candidate {updated.InstanceIndex}.")).ConfigureAwait(true);

        return View(next, note);
    }

    // A note on the run's current step. While the flow waits (the seats work, a live recheck, a plan ratification) the note is
    // followed by the wait itself, so the flows index keeps showing the wait rather than a running step.
    private DigitalBrain.Signal[] WorkNote(string detail, Waiting? waiting = null)
    {
        var shown = waiting ?? State.Waiting;
        var note = new FlowStep(Id.ToString(), shown?.Step ?? State.Current ?? Work, StepOutcome.Started, detail);
        return shown is null ? [note] : [note, new FlowWaiting(Id.ToString(), shown.Step, shown.Reason, shown.ConfirmationPlanId)];
    }

    private WorkbenchView View(EngineerRun inner, string? note = null)
        => new(
            RunId: EffectiveRunId(inner),
            Goal: inner.Goal,
            Stage: State.Current ?? State.Status.ToString(),
            PlanRatified: inner.RatifiedPlan is { Ratified: true },
            RequiresRatification: inner.RequirePlanRatification,
            Slices: inner.RatifiedPlan?.Slices ?? inner.Plan?.Slices ?? [],
            Candidates:
            [
                .. inner.Instances.Select(i => new WorkbenchCandidate(
                    i.InstanceIndex,
                    i.Lease?.BranchName,
                    i.Commit?.Commit.Value,
                    i.Commit?.ChangedFiles.Select(static f => f.Value).ToArray() ?? [],
                    i.Build?.Succeeded,
                    i.Live?.Succeeded,
                    i.SelfReview is { } review ? !review.HasBlocking : null,
                    i.FailureDetail)),
            ],
            SkippedGates: [.. inner.Verification.SkippedGates],
            ApprovalPlanId: inner.Approval?.PlanId,
            Note: note);
}
