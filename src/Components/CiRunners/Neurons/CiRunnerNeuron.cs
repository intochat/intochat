using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.OciEngine;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.CiRunners;

[ExportableState]
internal sealed record CiRunnerNeuronState(
    string[] MonitoredRepositories,
    bool Paused,
    bool PausedAutomatically,
    string? PauseReason)
{
    public CiRunnerNeuronState() : this([], false, false, null) { }
}

[Neuron(ICiRunnerPool.ModuleId)]
internal sealed class CiRunnerNeuron(
    CiRunnerControlClient? controlClient = null,
    CiRunnerSchedulePolicy? schedulePolicy = null,
    IOciEngineSupervisor? ociSupervisor = null,
    PinVaultStatusReader? pinVaultReader = null,
    PinVaultProvisioner? pinVaultProvisioner = null,
    TimeProvider? clock = null,
    ILogger<CiRunnerNeuron>? logger = null) : Neuron<CiRunnerNeuronState>, ICiRunnerPool
{
    private readonly CiRunnerControlClient _client = controlClient ?? new CiRunnerControlClient();
    private readonly CiRunnerSchedulePolicy _policy = schedulePolicy ?? new CiRunnerSchedulePolicy();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<CiRunnerNeuron>.Instance;
    private readonly Dictionary<string, (string Repo, string Job, CiRunnerSlotTier Tier, DateTimeOffset StartedAt)> _activeJobs = new(StringComparer.Ordinal);

    public async Task<CiRunnerPoolSnapshot> Status(CancellationToken ct = default)
    {
        var tokenUnlocked = await IsCiTokenUnlockedInRamAsync(ct);
        var snapshot = await _client.GetStatusAsync(tokenUnlocked, State.MonitoredRepositories, ct);
        if (!snapshot.DaemonReachable && State.Paused) { snapshot = snapshot with { Paused = true }; }
        if (snapshot.DaemonReachable)
        {
            snapshot = await ReconcilePolicyAndJobsAsync(snapshot, tokenUnlocked, ct);
        }

        return snapshot;
    }

    public Task<string> DoctorJson(CancellationToken ct = default) => _client.RunDoctorJsonAsync(ct);

    public Task<string> ReadJobLogs(string podOrJobId, int tailLines = 200, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(podOrJobId);
        return _client.ReadLogsAsync(podOrJobId, tailLines, ct);
    }

    public async Task<CiRunnerPoolSnapshot> ConfigureRepositories(string[] repositories, CancellationToken ct = default)
    {
        RequireOwnerOrModule();
        ArgumentNullException.ThrowIfNull(repositories);
        var cleaned = repositories.Where(static r => !string.IsNullOrWhiteSpace(r)).Select(static r => r.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (ociSupervisor is not null && cleaned.Length > 0) { _ = await ociSupervisor.EnsureStartedAsync(ct); }
        await Save(State with { MonitoredRepositories = cleaned }, new CiRunnerPoolStateChanged(State.Paused, "repositories_configured"));
        var tokenUnlocked = await IsCiTokenUnlockedInRamAsync(ct);
        var snapshot = await _client.GetStatusAsync(tokenUnlocked, cleaned, ct);
        return snapshot with { MonitoredRepositories = cleaned };
    }

    public async Task<CiRunnerPoolSnapshot> Pause(string? reason = null, CancellationToken ct = default)
    {
        RequireOwnerOrModule();
        var effectiveReason = string.IsNullOrWhiteSpace(reason) ? "operator_pause" : reason.Trim();
        var tokenUnlocked = await IsCiTokenUnlockedInRamAsync(ct);
        var snapshot = await TryMutateRemoteAsync(() => _client.PauseAsync(effectiveReason, tokenUnlocked, State.MonitoredRepositories, ct), tokenUnlocked, pausedFallback: true, ct);
        await Save(State with { Paused = true, PausedAutomatically = false, PauseReason = effectiveReason }, new CiRunnerPoolStateChanged(true, effectiveReason));
        return snapshot;
    }

    public async Task<CiRunnerPoolSnapshot> Resume(CancellationToken ct = default)
    {
        RequireOwnerOrModule();
        if (ociSupervisor is not null) { _ = await ociSupervisor.EnsureStartedAsync(ct); }
        var tokenUnlocked = await IsCiTokenUnlockedInRamAsync(ct);
        var snapshot = await TryMutateRemoteAsync(() => _client.ResumeAsync(tokenUnlocked, State.MonitoredRepositories, ct), tokenUnlocked, pausedFallback: false, ct);
        await Save(State with { Paused = false, PausedAutomatically = false, PauseReason = null }, new CiRunnerPoolStateChanged(false, "operator_resume"));
        return snapshot;
    }

    public async Task<bool> TriggerGuiUnlock(CancellationToken ct = default)
    {
        RequireOwnerOrModule();
        if (pinVaultProvisioner is null) { return false; }
        var result = await pinVaultProvisioner.UnlockWithGuiAsync(entryName: null, ct);
        return result.Succeeded;
    }

    private async Task<CiRunnerPoolSnapshot> ReconcilePolicyAndJobsAsync(CiRunnerPoolSnapshot snapshot, bool tokenUnlocked, CancellationToken ct)
    {
        var decision = _policy.Evaluate(snapshot.MemoryAvailableMiB, snapshot.Paused, State.PausedAutomatically);
        if (decision.ShouldPause && !snapshot.Paused)
        {
            snapshot = await _client.PauseAsync(decision.Reason, tokenUnlocked, State.MonitoredRepositories, ct);
            await Save(State with { Paused = true, PausedAutomatically = true, PauseReason = decision.Reason }, new CiRunnerPoolStateChanged(true, decision.Reason ?? "auto_pause"));
        }
        else if (decision.ShouldAutoResume && snapshot.Paused)
        {
            snapshot = await _client.ResumeAsync(tokenUnlocked, State.MonitoredRepositories, ct);
            await Save(State with { Paused = false, PausedAutomatically = false, PauseReason = null }, new CiRunnerPoolStateChanged(false, decision.Reason ?? "auto_resume"));
        }

        await TrackJobTransitionsAsync(snapshot.Pods);
        return snapshot;
    }

    private async Task<CiRunnerPoolSnapshot> TryMutateRemoteAsync(Func<Task<CiRunnerPoolSnapshot>> remoteCall, bool tokenUnlocked, bool pausedFallback, CancellationToken ct)
    {
        try { return await remoteCall(); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "ci-runners daemon unreachable; recording local paused={Paused} state.", pausedFallback);
            return CiRunnerControlClient.BuildOfflineSnapshot(tokenUnlocked, State.MonitoredRepositories, ex.Message) with { Paused = pausedFallback };
        }
    }

    private async Task<bool> IsCiTokenUnlockedInRamAsync(CancellationToken ct)
    {
        if (pinVaultReader is null) { return false; }
        try
        {
            var snap = await pinVaultReader.ReadAsync(ct);
            return snap.Entries.Any(static e => e.UnlockedInRam
                && (e.Name.Contains("ci", StringComparison.OrdinalIgnoreCase)
                    || e.Name.Contains("github", StringComparison.OrdinalIgnoreCase)
                    || (e.Tags is not null && e.Tags.Any(static t => t.Contains("ci-runners", StringComparison.OrdinalIgnoreCase)))));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "PinVault status unavailable while probing CI token state.");
            return false;
        }
    }

    private async Task TrackJobTransitionsAsync(CiRunnerPodStatus[] pods)
    {
        var now = _clock.GetUtcNow();
        var seenActiveIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pod in pods)
        {
            if (pod.State == CiRunnerPodState.RunningJob)
            {
                _ = seenActiveIds.Add(pod.PodId);
                if (!_activeJobs.ContainsKey(pod.PodId))
                {
                    var (repo, job) = (pod.Repository ?? "unknown", pod.WorkflowJobName ?? "job");
                    _activeJobs[pod.PodId] = (repo, job, pod.Tier, pod.StartedAtUtc ?? now);
                    await Publish(new CiJobStarted(pod.PodId, repo, job, pod.Tier));
                }
            }
            else if (_activeJobs.Remove(pod.PodId, out var prev))
            {
                await Publish(new CiJobCompleted(pod.PodId, prev.Repo, prev.Job, pod.State != CiRunnerPodState.Faulted, (int)Math.Max(0, (now - prev.StartedAt).TotalSeconds)));
            }
        }

        foreach (var staleId in _activeJobs.Keys.Where(id => !seenActiveIds.Contains(id)).ToArray())
        {
            if (_activeJobs.Remove(staleId, out var done))
            {
                await Publish(new CiJobCompleted(staleId, done.Repo, done.Job, Succeeded: true, (int)Math.Max(0, (now - done.StartedAt).TotalSeconds)));
            }
        }
    }

    private void RequireOwnerOrModule()
    {
        Caller? caller;
        try { caller = Context.Caller; }
        catch (InvalidOperationException) { return; }

        if (caller is null) { throw new UnauthorizedAccessException("CiRunnerPool mutations require an authenticated owner caller."); }
        if (caller.Actor is Actor.Kernel or Actor.Module { Id: ICiRunnerPool.ModuleId } || caller.CanInvokePersonOnly(Id.Brain) || caller.Standing == Standing.Owner || caller.IsOwnerPresent)
        {
            return;
        }

        throw new UnauthorizedAccessException("Only the brain owner may mutate the self-hosted CI runner pool.");
    }
}
