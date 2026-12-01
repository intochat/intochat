using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Flows;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Flows;

/// <summary>
/// Paired-PC engineering: runs one candidate of an engineering run on this Desktop PC as a local <see cref="EngineerFlow"/> run,
/// the same @engineer seat and workbench rules as any run, started with <c>PauseAtApprovalGate</c>. It streams each step back to
/// Cloud as <see cref="EngineeringStreamChunk"/> and always stops at <c>approval-gate</c> with a SHA-locked
/// <see cref="ConnectedEngineeringChangeSet"/> and receipt: pushing and the Draft PR stay with the person in Cloud. It fails
/// closed unless the commit passed build-and-test and live verification on this PC.
/// </summary>
// Runs connected engineering on a Paired PC for the brain's owner, while they are away (owner decision (a), 30 Nov 2026). It
// declares no owner act: none of the existing owner checks admits its caller today.
[DigitalBrain.Access.OwnerDelegate(DelegateName, Acts = [])]
internal sealed class LocalConnectedEngineeringExecutor(
    INeuronProxies proxies,
    IWorkTree workTree,
    MachineId? thisMachine = null,
    DigitalBrain.Access.EdgeAuthority? edge = null,
    IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient? identity = null,
    ILogger<LocalConnectedEngineeringExecutor>? logger = null,
    TimeProvider? clock = null) : IStreamingLocalEngineeringExecutor
{
    // The Paired-PC lane's calls carry the devices module as their caller, as the device worker's own calls do: the run's start
    // is stamped as coming from that lane, and a host without an edge authority makes uncalled calls the kernel refuses.
    internal const string DelegateName = "devices.connected-engineering";
    private const string PairedPcLane = "devices";

    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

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
        var repoSlug = string.IsNullOrWhiteSpace(request.RepoSlug) ? "os" : request.RepoSlug.Trim();
        var goal = request.Goal?.Trim() ?? string.Empty;
        var diagnostics = new List<string>();
        var timeoutSeconds = Math.Clamp(request.TimeoutSeconds, 15, 900);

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

        if (string.IsNullOrWhiteSpace(goal))
        {
            yield return Fail(EngineerFlow.Work, "Connected engineering requires a non-empty goal.");
            yield break;
        }

        RepositoryId repository;
        try
        {
            repository = RepositoryId.Parse(repoSlug);
            _ = workTree.ResolveRepository(repository);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not resolve repository '{RepoSlug}' on Paired PC.", repoSlug);
            diagnostics.Add(ex.Message);
            repository = null!;
        }

        if (repository is null)
        {
            yield return Fail(EngineerFlow.Work, $"Could not resolve repository '{repoSlug}' on Paired PC: {diagnostics.LastOrDefault()}");
            yield break;
        }

        var brain = new BrainId(request.BrainId);
        var flows = proxies.Get<IFlows>(IFlows.Key(brain.Value));
        var payload = new EngineerStartRequest(
            RunId: runId,
            Repository: repository.Value,
            Goal: goal,
            InstanceCount: 1,
            RequestedBaseBranch: string.IsNullOrWhiteSpace(request.RequestedBaseBranch) ? null : request.RequestedBaseBranch.Trim(),
            Harness: request.Harness,
            CleanupTargets: request.CleanupTargets,
            Slices: TryDeserializeSlices(request.SlicesJson),
            PauseAtApprovalGate: true).ToStartJson();

        string? flowId = null;
        string? startError = null;
        DigitalBrain.Access.Caller? onBehalf = null;
        try
        {
            onBehalf = await LinkedOwnerCallerAsync(brain, ct).ConfigureAwait(false);
            using (edge?.Enter(onBehalf))
            {
                flowId = await flows.Start(IEngineerRuns.EngineerFlow, goal.Length <= 56 ? goal : goal[..56], null, payload, ct, flowId: runId).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not start the local engineering run '{RunId}' on Paired PC.", runId);
            startError = $"Could not start the engineering run on Paired PC: {ex.Message}";
        }

        if (flowId is null)
        {
            yield return Fail(EngineerFlow.Work, startError ?? "The engineering run did not start on Paired PC.");
            yield break;
        }

        yield return new EngineeringStreamChunk(Stage: EngineerFlow.Work, Progress: $"@engineer is working on '{goal}' on Paired PC for repository '{repository.Value}'...");

        // flows.Start answers the run's full flow id ({brain}/flow.engineer/{run}).
        var run = proxies.Get<IFlowStarter>(NeuronId.Parse(flowId));
        var handedOff = false;
        try
        {
            var deadline = _clock.GetUtcNow().AddSeconds(timeoutSeconds);
            var reported = 0;
            FlowView? view = null;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                view = await AsPairedPcLane(brain, () => flows.Read(flowId, ct)).ConfigureAwait(false);
                if (view is not null)
                {
                    for (; reported < view.Done.Length; reported++)
                    {
                        yield return new EngineeringStreamChunk(Stage: view.Done[reported], Progress: $"Completed {view.Done[reported]} on Paired PC.");
                    }

                    if (view.Status is FlowStatus.Failed or FlowStatus.Cancelled or FlowStatus.Completed || view.WaitingStep == EngineerFlow.ApprovalGate)
                    {
                        break;
                    }
                }

                if (_clock.GetUtcNow() >= deadline)
                {
                    yield return Fail(view?.Current ?? EngineerFlow.Work, string.Create(CultureInfo.InvariantCulture, $"timeout: the engineering run exceeded {timeoutSeconds}s execution cap on Paired PC."));
                    yield break;
                }

                await Task.Delay(PollInterval, _clock, ct).ConfigureAwait(false);
            }

            var head = await AsPairedPcLane(brain, run.Head).ConfigureAwait(false);
            var inner = JsonSerializer.Deserialize<EngineerRun>(head.InnerJson, EngineerFlow.Json) ?? new EngineerRun();
            var winner = inner.SelectedInstance;
            if (view.WaitingStep != EngineerFlow.ApprovalGate || winner is not { Commit: { } verified, Lease: { } lease })
            {
                yield return Fail(view.Current ?? EngineerFlow.Work, view.Detail ?? inner.WorkFailure ?? "No verified commit produced on Paired PC.");
                yield break;
            }

            diagnostics.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"commit.sha-locked · {verified.Commit.Value} ({verified.ChangedFiles.Length} file(s), +{verified.Additions}/-{verified.Deletions})"));
            if (winner.Build?.Summary is { Length: > 0 } buildSummary) { diagnostics.Add(buildSummary); }
            if (winner.Live is { } live) { diagnostics.AddRange(live.TraceSummaries.Prepend(live.Summary).Where(static line => !string.IsNullOrWhiteSpace(line))); }

            // Fail closed: the Paired PC hands Cloud only a commit that built and was verified live here.
            if (winner.Build is not { Succeeded: true } || winner.Live is not { Succeeded: true })
            {
                yield return Fail(
                    EngineerFlow.Work,
                    winner.Build is not { Succeeded: true }
                        ? winner.Build?.Summary ?? "Build verification did not pass on Paired PC."
                        : "live-verify-unconfigured: the commit was not verified live on this Paired PC; fail-closed refusal.");
                yield break;
            }

            var commitSha = verified.Commit.Value;
            var changedFiles = verified.ChangedFiles.Select(static f => f.Value).ToArray();
            var summaryText = string.Create(
                CultureInfo.InvariantCulture,
                $"Paired PC verified commit `{commitSha}` ({changedFiles.Length} file(s), +{verified.Additions}/-{verified.Deletions}) ($0 Azure compute) and paused at `approval-gate` for human Draft PR approval.");
            var response = new ConnectedEngineeringResponse(
                Ok: true,
                RunId: runId,
                FlowId: flowId,
                Stage: EngineerFlow.ApprovalGate,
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
                    CandidateHostKind: "ConnectedPC/EngineerFlow",
                    VerificationSummary: winner.Live.Summary ?? winner.Build.Summary),
                DiagnosticsAndTraces: [.. diagnostics],
                SummaryText: summaryText,
                Error: null,
                ExecutedByMachineId: thisMachine?.Value);

            handedOff = true;
            yield return new EngineeringStreamChunk(
                Stage: EngineerFlow.ApprovalGate,
                Progress: summaryText,
                Done: true,
                Result: response);
        }
        finally
        {
            // Anything but the hand-off at approval-gate (a failure, a fail-closed refusal, the timeout, a cancellation) cancels the
            // local run and cleans its worktrees once.
            if (!handedOff)
            {
                await AbandonRunAsync(brain, flowId, run, onBehalf).ConfigureAwait(false);
            }
        }
    }

    // The run starts for the person who owns the brain this PC's device link serves, via that device link: its stamped Owner is
    // that person and its seats act for them. The brain must be the one the link serves, connected and consenting to connected
    // engineering; the owner is read from the directory, never from the job.
    private async Task<DigitalBrain.Access.Caller> LinkedOwnerCallerAsync(BrainId brain, CancellationToken ct)
    {
        var authority = edge ?? throw new UnauthorizedAccessException("No edge authority is hosted on this Paired PC.");
        var link = new NeuronId(brain, "devices.link", "device-link");
        var status = await AsPairedPcLane(brain, () => proxies.Get<IntoChat.OS.Modules.Devices.Link.IDeviceLink>(link).Status()).ConfigureAwait(false);
        if (status is not { State: IntoChat.OS.Modules.Devices.Link.LinkState.Connected, AllowConnectedEngineering: true })
        {
            throw new UnauthorizedAccessException($"Brain '{brain.Value}' is not served by a connected device link that allows connected engineering on this PC.");
        }

        var owner = identity is null
            ? null
            : await IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwners.VerifiedOwnerAsync(identity, brain.Value, ct).ConfigureAwait(false);
        return owner is null
            ? throw new UnauthorizedAccessException($"Brain '{brain.Value}' has no verified owner on this PC to run engineering for.")
            : authority.OnBehalfOf(new DigitalBrain.Access.Actor.Person(owner.OwnerPrincipalId, owner.AccountId), brain, typeof(LocalConnectedEngineeringExecutor), via: link);
    }

    // Best effort and bounded: the run is cancelled for its person (it stops at the next step), then every worktree lease it holds
    // is cleaned. A failure here is logged; it never replaces the failure the relay reports.
    private async Task AbandonRunAsync(BrainId brain, string flowId, IFlowStarter run, DigitalBrain.Access.Caller? onBehalf)
    {
        const string reason = "The Paired-PC engineering job ended without a hand-off.";
        var runId = NeuronId.Parse(flowId);
        // Abort and Stop interleave with a run that is busy in a workbench call: the in-flight harness, build or live check observes
        // the abort, the seat's turn stops, and no further workbench call is accepted, so nothing edits a cleaned worktree.
        try
        {
            using (onBehalf is not null ? edge?.Enter(onBehalf) : null)
            {
                await proxies.Get<IEngineerFlow>(runId).Abort(reason).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "Could not abort the local engineering run '{FlowId}' on Paired PC.", flowId);
        }

        try
        {
            using (onBehalf is not null ? edge?.Enter(onBehalf) : null)
            {
                await proxies.Get<IntoChat.OS.Modules.Flutter.Conversations.IConversation>(new NeuronId(brain, IntoChat.OS.Modules.Flutter.Conversations.IConversation.Type, EngineerSpecialist.SeatKey(runId.Key, 0))).Stop().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "Could not stop the @engineer seat of '{FlowId}' on Paired PC.", flowId);
        }

        WorkTreeLease[] leases = [];
        try
        {
            var head = await AsPairedPcLane(brain, run.Head).ConfigureAwait(false);
            var inner = JsonSerializer.Deserialize<EngineerRun>(head.InnerJson, EngineerFlow.Json) ?? new EngineerRun();
            // A run that failed may be cleaning its own worktrees right now; each lease is cleaned once, by whoever claims it first.
            leases = [.. inner.Instances.Select(static i => i.Lease).OfType<WorkTreeLease>().DistinctBy(static l => l.EffectiveLeaseId)];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "Could not read the local engineering run '{FlowId}' to clean its worktrees on Paired PC.", flowId);
        }

        foreach (var lease in leases)
        {
            await CleanupBestEffortAsync(lease).ConfigureAwait(false);
        }

        // The cancel is sent, not awaited: it settles in the run's own turn once its workbench call returned.
        using (onBehalf is not null ? edge?.Enter(onBehalf) : null)
        {
            var cancel = proxies.Get<IFlows>(IFlows.Key(brain.Value)).Cancel(flowId, reason, CancellationToken.None);
            _ = cancel.ContinueWith(
                task => _logger.LogDebug(task.Exception, "Could not cancel the local engineering run '{FlowId}' on Paired PC.", flowId),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private async Task<T> AsPairedPcLane<T>(BrainId brain, Func<Task<T>> call)
    {
        using var scope = edge?.Enter(edge.Module(PairedPcLane, brain));
        return await call().ConfigureAwait(false);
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

    private async Task CleanupBestEffortAsync(WorkTreeLease lease)
    {
        try
        {
            using var cleanupCts = new CancellationTokenSource(CleanupTimeout);
            await EngineerRunPorts.CleanupOnceAsync(workTree, [lease], cleanupCts.Token).ConfigureAwait(false);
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
}
