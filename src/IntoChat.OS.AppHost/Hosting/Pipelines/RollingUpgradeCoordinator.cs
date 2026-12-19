using System.Globalization;
using IntoChat.Aspire.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StagedKernelPointer = IntoChat.OS.Release.Hosting.StagedKernelPointer;

namespace IntoChat.OS.Aspire.Hosting;

public sealed class RollingKernelUpgradeCoordinator(
    IRollingReplicaOperator replicaOperator,
    TimeProvider? timeProvider = null,
    ILogger? logger = null)
{
    public static readonly TimeSpan DefaultReplicaReadyTimeout = TimeSpan.FromSeconds(15);

    private readonly IRollingReplicaOperator _operator = replicaOperator ?? throw new ArgumentNullException(nameof(replicaOperator));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    public async Task<RollingKernelUpgradeReport> ExecuteAsync(string repoRoot, string gatewayBaseUrl, IReadOnlyList<string> instances, string? candidateRevision = null, TimeSpan? replicaTimeout = null, TimeSpan? drainDelay = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(gatewayBaseUrl);
        ArgumentNullException.ThrowIfNull(instances);

        var ordered = instances.Where(static i => !string.IsNullOrWhiteSpace(i)).ToArray();
        if (ordered.Length == 0) { return new RollingKernelUpgradeReport(false, false, "No kernel replica instances were supplied.", null, null, false, []); }

        var steps = new List<string>();
        if (await VerifyFailureAsync(repoRoot, steps, cancellationToken).ConfigureAwait(false) is { } failed) { return failed; }

        var revision = StagedKernelStore.NormalizeRevisionTag(string.IsNullOrWhiteSpace(candidateRevision) ? _timeProvider.GetUtcNow().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) : candidateRevision);
        var priorPointer = StagedKernelStore.ReadPointer(repoRoot);
        var priorInstances = ordered.ToDictionary(static i => i, i => StagedKernelStore.ReadInstancePointer(repoRoot, i), StringComparer.Ordinal);
        var stagedBinaries = await _operator.StageRevisionAsync(repoRoot, revision, ordered, cancellationToken).ConfigureAwait(false);
        steps.Add($"stage:{revision}:count={stagedBinaries.Count}");

        var timeout = replicaTimeout ?? DefaultReplicaReadyTimeout;
        var secondary = ordered[^1];
        var previousRevision = priorInstances[secondary]?.Revision ?? priorPointer?.Revision;
        if (!await RollReplicaAsync(repoRoot, gatewayBaseUrl, secondary, revision, stagedBinaries[secondary], previousRevision, timeout, steps, cancellationToken).ConfigureAwait(false))
        {
            return await RollbackSecondaryAsync(repoRoot, gatewayBaseUrl, secondary, revision, priorInstances[secondary], priorPointer, timeout, steps, cancellationToken).ConfigureAwait(false);
        }

        return await RollPrimariesAsync(repoRoot, gatewayBaseUrl, ordered, ordered[..^1], revision, previousRevision, stagedBinaries, priorInstances, priorPointer, timeout, drainDelay ?? AspireModuleHosting.DrainDelay, steps, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RollingKernelUpgradeReport?> VerifyFailureAsync(string repoRoot, List<string> steps, CancellationToken ct)
    {
        var verification = await _operator.VerifyCandidateAsync(repoRoot, ct).ConfigureAwait(false);
        steps.Add($"verify-candidate:passed={verification.Passed},candidate={verification.CandidateScore},baseline={verification.BaselineScore}");
        if (verification.Passed && verification.CandidateScore >= verification.BaselineScore)
        {
            return null;
        }

        var reason = string.Create(
            CultureInfo.InvariantCulture,
            $"Candidate verification failed before staging: passed={verification.Passed}, score={verification.CandidateScore} < baseline={verification.BaselineScore}.");
        _logger.LogWarning("{Reason}", reason);
        return new RollingKernelUpgradeReport(false, false, reason, null, null, false, [.. steps]);
    }

    private async Task<bool> RollReplicaAsync(
        string repoRoot,
        string gatewayBaseUrl,
        string instance,
        string revision,
        string binaryPath,
        string? previousRevision,
        TimeSpan timeout,
        List<string> steps,
        CancellationToken ct)
    {
        StagedKernelStore.UpdateInstancePointer(repoRoot, instance, revision, binaryPath, previousRevision, _timeProvider.GetUtcNow());
        steps.Add($"pointer-updated:{instance}->{revision}");

        var restarted = await _operator.RestartInstanceAsync(instance, ct).ConfigureAwait(false);
        steps.Add($"restart:{instance}:{(restarted ? "ok" : "failed")}");

        var healthy = restarted && await _operator.AwaitInstanceReadyAndScorecardAsync(gatewayBaseUrl, instance, timeout, ct).ConfigureAwait(false);
        steps.Add($"probe:{instance}:{(healthy ? "ready" : "failed")}");
        return healthy;
    }

    private async Task<RollingKernelUpgradeReport> RollbackSecondaryAsync(
        string repoRoot,
        string gatewayBaseUrl,
        string secondary,
        string revision,
        StagedKernelPointer? priorInstance,
        StagedKernelPointer? priorGlobal,
        TimeSpan timeout,
        List<string> steps,
        CancellationToken ct)
    {
        var revertedRev = RestoreReplicaPointer(repoRoot, secondary, priorInstance, priorGlobal, _timeProvider.GetUtcNow());
        steps.Add($"rollback-pointer:{secondary}->{revertedRev ?? "<removed>"}");

        var rollbackRestarted = await _operator.RestartInstanceAsync(secondary, ct).ConfigureAwait(false);
        steps.Add($"rollback-restart:{secondary}:{(rollbackRestarted ? "ok" : "failed")}");

        var rollbackReady = rollbackRestarted && await _operator.AwaitInstanceReadyAndScorecardAsync(gatewayBaseUrl, secondary, timeout, ct).ConfigureAwait(false);
        steps.Add($"rollback-probe:{secondary}:{(rollbackReady ? "ready" : "failed")}");

        var summary = rollbackReady
            ? $"Rolling kernel upgrade aborted: '{secondary}' failed verification within {timeout.TotalSeconds:0}s and was rolled back to '{revertedRev ?? "previous"}'; primary replicas were untouched."
            : $"Rolling kernel upgrade aborted: '{secondary}' failed verification within {timeout.TotalSeconds:0}s, pointer reverted to '{revertedRev ?? "previous"}', but rollback readiness check failed.";
        return new RollingKernelUpgradeReport(false, true, summary, revision, revertedRev, false, [.. steps]);
    }

    private async Task<RollingKernelUpgradeReport> RollPrimariesAsync(string repoRoot, string gatewayBaseUrl, string[] ordered, string[] primaries, string revision, string? previousRevision, IReadOnlyDictionary<string, string> stagedBinaries, Dictionary<string, StagedKernelPointer?> priorInstances, StagedKernelPointer? priorPointer, TimeSpan timeout, TimeSpan drain, List<string> steps, CancellationToken ct)
    {
        var osATouched = false;
        foreach (var primary in primaries)
        {
            await Task.Delay(drain, _timeProvider, ct).ConfigureAwait(false);
            steps.Add($"drain-delay:{drain.TotalSeconds:0.###}s");

            osATouched = true;
            var prevPrimaryRev = priorInstances[primary]?.Revision ?? priorPointer?.Revision;
            if (!await RollReplicaAsync(repoRoot, gatewayBaseUrl, primary, revision, stagedBinaries[primary], prevPrimaryRev, timeout, steps, ct).ConfigureAwait(false))
            {
                return new RollingKernelUpgradeReport(false, false, $"Rolling kernel upgrade partially failed while rolling primary replica '{primary}' to '{revision}'.", revision, previousRevision, osATouched, [.. steps]);
            }
        }

        return new RollingKernelUpgradeReport(true, false, $"Rolling kernel upgrade to '{revision}' succeeded across [{string.Join(", ", ordered)}].", revision, previousRevision, osATouched, [.. steps]);
    }

    private static string? RestoreReplicaPointer(
        string repoRoot,
        string instanceName,
        StagedKernelPointer? priorInstance,
        StagedKernelPointer? priorGlobal,
        DateTimeOffset now)
    {
        var fallbackRev = priorInstance?.Revision ?? priorGlobal?.Revision;
        var fallbackBinary = ResolveFallbackBinary(instanceName, priorInstance, priorGlobal);
        if (!string.IsNullOrWhiteSpace(fallbackRev) && !string.IsNullOrWhiteSpace(fallbackBinary))
        {
            StagedKernelStore.UpdateInstancePointer(repoRoot, instanceName, fallbackRev, fallbackBinary, priorInstance?.PreviousRevision ?? priorGlobal?.PreviousRevision, now);
            return fallbackRev;
        }

        DeleteIfExists(StagedKernelStore.InstancePointerPath(repoRoot, instanceName));
        if (priorGlobal is not null)
        {
            StagedKernelStore.WritePointer(repoRoot, priorGlobal.Revision, priorGlobal.Instances, priorGlobal.PreviousRevision, now);
            return priorGlobal.Revision;
        }

        DeleteIfExists(StagedKernelStore.PointerPath(repoRoot));
        return null;
    }

    private static string? ResolveFallbackBinary(string instanceName, StagedKernelPointer? priorInstance, StagedKernelPointer? priorGlobal)
        => priorInstance?.Instances.TryGetValue(instanceName, out var instBin) == true
            ? instBin
            : priorGlobal?.Instances.TryGetValue(instanceName, out var globalBin) == true
                ? globalBin
                : null;

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
