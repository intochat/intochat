using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.DevBox;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;

namespace IntoChat.OS.Modules.AI.Orchestration;

[GenerateSerializer, Alias("ai.orchestration.state")]
internal sealed record MissionOrchestratorState
{
    [Id(0)] public MissionSnapshot[] Missions { get; init; } = [];

    public MissionSnapshot? Find(string missionId)
        => Array.Find(Missions, m => string.Equals(m.MissionId, missionId, StringComparison.Ordinal));

    public MissionSnapshot Require(string missionId)
        => Find(missionId) ?? throw new ArgumentException($"Mission '{missionId}' was not found.", nameof(missionId));

    public MissionOrchestratorState Upsert(MissionSnapshot updated)
    {
        var list = Missions
            .Where(m => !string.Equals(m.MissionId, updated.MissionId, StringComparison.Ordinal))
            .TakeLast(MissionAggregate.MaxMissions - 1)
            .Append(updated)
            .ToArray();
        return this with { Missions = list };
    }
}

[Neuron("ai.orchestration"), DurableNeuron]
internal sealed partial class MissionOrchestratorNeuron(ILogger<MissionOrchestratorNeuron>? logger = null)
    : Neuron<MissionOrchestratorState>, IMissionOrchestrator
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<MissionOrchestratorNeuron>.Instance;

    static MissionOrchestratorNeuron() => RuntimeProtocol.Register(MissionOrchestrationJsonContext.Default);

    public async Task<MissionSnapshot> PlanMission(MissionPlanSpec spec, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var (snapshot, readySignals) = MissionAggregate.Create(spec, Context.Time.GetUtcNow());
        var signals = new List<Signal>(readySignals.Length + 2) { MissionAggregate.ToChangedSignal(snapshot) };
        signals.AddRange(readySignals);
        await Save(State.Upsert(snapshot), [.. signals]);
        await MirrorToWorkLedgerIfAvailableAsync(snapshot, ct);
        return snapshot;
    }

    public async Task<MissionSnapshot> AttachWorkspaceLease(string missionId, string stageId, WorkspaceLease lease, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var next = MissionAggregate.AttachLease(State.Require(missionId), stageId, lease);
        await Store(State.Upsert(next));
        return next;
    }

    public async Task<MissionSnapshot> StartStage(string missionId, string stageId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var next = MissionAggregate.StartStage(State.Require(missionId), stageId, Context.Time.GetUtcNow());
        await Save(State.Upsert(next), [MissionAggregate.ToChangedSignal(next)]);
        await MirrorToWorkLedgerIfAvailableAsync(next, ct);
        return next;
    }

    public async Task<MissionSnapshot> CompleteStage(string missionId, string stageId, MissionStageOutcome outcome, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var (next, newlyReady, leasesToFinalize) = MissionAggregate.CompleteStage(State.Require(missionId), stageId, outcome, Context.Time.GetUtcNow());
        if (leasesToFinalize.Length > 0)
        {
            next = await FinalizeWorkspaceLeasesAsync(next, leasesToFinalize, succeeded: true, ct);
        }

        var signals = new List<Signal>(newlyReady.Length + 1) { MissionAggregate.ToChangedSignal(next) };
        signals.AddRange(newlyReady);
        await Save(State.Upsert(next), [.. signals]);
        await MirrorToWorkLedgerIfAvailableAsync(next, ct);
        return next;
    }

    public async Task<MissionSnapshot> FailStage(string missionId, string stageId, string error, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var (next, leases) = MissionAggregate.FailOrCancel(State.Require(missionId), stageId, string.IsNullOrWhiteSpace(error) ? "Mission stage failed." : error.Trim(), cancelled: false, Context.Time.GetUtcNow());
        if (leases.Length > 0)
        {
            next = await FinalizeWorkspaceLeasesAsync(next, leases, succeeded: false, ct);
        }

        await Save(State.Upsert(next), [MissionAggregate.ToChangedSignal(next)]);
        await MirrorToWorkLedgerIfAvailableAsync(next, ct);
        return next;
    }

    public async Task<MissionSnapshot> CancelMission(string missionId, string? reason = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var (next, leases) = MissionAggregate.FailOrCancel(State.Require(missionId), null, string.IsNullOrWhiteSpace(reason) ? "Cancelled by caller." : reason.Trim(), cancelled: true, Context.Time.GetUtcNow());
        if (leases.Length > 0)
        {
            next = await FinalizeWorkspaceLeasesAsync(next, leases, succeeded: false, ct);
        }

        await Save(State.Upsert(next), [MissionAggregate.ToChangedSignal(next)]);
        await MirrorToWorkLedgerIfAvailableAsync(next, ct);
        return next;
    }

    public Task<MissionSnapshot?> InspectMission(string missionId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        return Task.FromResult(State.Find(missionId));
    }

    public Task<MissionSnapshot[]> ListMissions(bool activeOnly = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var items = activeOnly
            ? [.. State.Missions.Where(static m => m.Status is not (MissionStatus.Succeeded or MissionStatus.Failed or MissionStatus.Cancelled))]
            : State.Missions;
        return Task.FromResult(items);
    }

    private async Task<MissionSnapshot> FinalizeWorkspaceLeasesAsync(MissionSnapshot snapshot, WorkspaceLease[] leases, bool succeeded, CancellationToken ct)
    {
        if (Context.ClassOf("ino.workbench") is null)
        {
            return snapshot;
        }

        var wb = Brain.Get<IInoWorkbench>(IInoWorkbench.DefaultKey);
        var updated = new List<WorkspaceLease>(leases.Length);
        foreach (var lease in leases)
        {
            if (lease.Cleaned || !lease.CleanupOnTerminal)
            {
                updated.Add(lease);
                continue;
            }

            try
            {
                var cleaned = succeeded && lease.MergeOnSuccess
                    ? (await wb.MergeAndCleanupWorktree(lease.WorktreeId, deleteBranch: true, ct: ct)).WorktreeCleaned
                    : await wb.CleanupWorktree(lease.WorktreeId, ct);
                updated.Add(lease with { Cleaned = cleaned });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogLeaseCleanupFailed(_logger, ex, snapshot.MissionId, lease.WorktreeId);
                updated.Add(lease);
            }
        }

        return snapshot with { ActiveLeases = [.. updated] };
    }

    private async Task MirrorToWorkLedgerIfAvailableAsync(MissionSnapshot snapshot, CancellationToken ct)
    {
        if (Context.ClassOf("ai.work") is null)
        {
            return;
        }

        try
        {
            var work = Brain.Get<IWork>(IWork.DefaultKey);
            var proj = MissionAggregate.ToWorkProjection(snapshot);
            _ = await work.Begin(proj.Owner, proj.Key, proj.Title, proj.Total, proj.ConversationKey, ct);
            if (proj.Phase == "completed")
            {
                await work.Complete(proj.WorkId, ct);
            }
            else if (proj.Phase == "failed")
            {
                await work.Fail(proj.WorkId, proj.Error ?? "Mission failed.", ct);
            }
            else if (proj.Phase == "cancelled")
            {
                _ = await work.Cancel(proj.WorkId, proj.Error, ct);
            }
            else if (proj.Done > 0)
            {
                await work.Advance(proj.WorkId, proj.Done, proj.Cursor, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogWorkMirrorSkipped(_logger, ex, snapshot.MissionId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace lease cleanup failed for mission '{MissionId}' worktree '{WorktreeId}'.")]
    private static partial void LogLeaseCleanupFailed(ILogger logger, Exception error, string missionId, string worktreeId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IWork projection mirror skipped for mission '{MissionId}'.")]
    private static partial void LogWorkMirrorSkipped(ILogger logger, Exception error, string missionId);
}
