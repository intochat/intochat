using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService
{
    private async Task<BrainVizObservatorySummaryProto> BuildObservatorySummaryAsync(
        BrainId brain, JarvisReadinessScorecard? scorecard, CancellationToken ct)
    {
        scorecard ??= await ReadOptionalAsync<JarvisReadinessScorecard?>(
            TimeSpan.FromMilliseconds(200),
            async token => _services.GetService<BrainResonanceCoordinator>() is { } c
                ? await c.HostFor(brain).GetReadinessScorecard(brain).AsTask().WaitAsync(token).ConfigureAwait(false)
                : null,
            null, "Resonance scorecard unavailable during observatory summary read.", ct).ConfigureAwait(false);
        var pinVaultStatus = await ReadPinVaultStatusAsync(ct).ConfigureAwait(false);
        var (activeCompartments, parkedCompartments, poolRamUsedMb, poolRamLimitMb) = await ReadSlotPoolSummaryAsync(ct).ConfigureAwait(false);
        var (replicaStatus, activeReplica) = ResolveReplicaTelemetry();
        return new BrainVizObservatorySummaryProto
        {
            System1OffloadPercent = scorecard?.System1OffloadPercent ?? 0.0,
            FractalDimension = scorecard?.FractalDimension ?? 0.0,
            PromotedRuleCount = scorecard?.PromotedRuleCount ?? 0,
            KnotCount = scorecard?.KnotCount ?? 0,
            MeanGateLatencyMs = scorecard?.LastFastPathLatencyMs ?? 0.0,
            PinVaultStatus = pinVaultStatus,
            ActiveCompartments = activeCompartments,
            ParkedCompartments = parkedCompartments,
            PoolRamUsedMb = poolRamUsedMb,
            PoolRamLimitMb = poolRamLimitMb,
            ReplicaStatus = replicaStatus,
            ActiveReplica = activeReplica,
        };
    }

    private async Task<string> ReadPinVaultStatusAsync(CancellationToken ct)
    {
        if (_services.GetService<PinVaultStatusReader>() is not { } reader) { return "Unavailable"; }
        var snapshot = await ReadOptionalAsync<PinVaultStatusSnapshot?>(
            TimeSpan.FromMilliseconds(200),
            async token => await reader.ReadAsync(token).ConfigureAwait(false),
            null,
            "PinVaultStatusReader unavailable during observatory summary read.",
            ct).ConfigureAwait(false);
        return snapshot is { Entries.Length: > 0 }
            ? (snapshot.Entries.Any(static e => e.UnlockedInRam) ? "Unlocked" : "Locked")
            : "Unavailable";
    }

    private async Task<(int Active, int Parked, double UsedMb, double LimitMb)> ReadSlotPoolSummaryAsync(CancellationToken ct)
    {
        if (_services.GetService<ICompartmentSlotPool>() is not { } slotPool) { return (0, 0, 0.0, 0.0); }
        var snap = await ReadOptionalAsync<CompartmentPoolSnapshot?>(
            TimeSpan.FromMilliseconds(250),
            token => slotPool.GetPoolSnapshotAsync(ct: token)!,
            null,
            "ICompartmentSlotPool unavailable during observatory summary read.",
            ct).ConfigureAwait(false);
        return snap is { Connected: true }
            ? (snap.ActiveSlots, snap.ParkedSlots, snap.LiveRamUsedBytes / 1048576.0, snap.PoolRamLimitBytes / 1048576.0)
            : (0, 0, 0.0, 0.0);
    }

    private async Task<T> ReadOptionalAsync<T>(TimeSpan timeout, Func<CancellationToken, Task<T>> read, T fallback, string debugMessage, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            return await read(cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogDebug(ex, debugMessage);
            return fallback;
        }
    }

    private async Task<T> TryReadAsync<T>(Func<Task<T>> read, T fallback, string message)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_message(_logger, ex, message);
            return fallback;
        }
    }

    private T? TryGetNeuronProxy<T>(NeuronId id) where T : class
    {
        if (_services.GetService<INeuronProxies>() is { } proxies)
        {
            try { return proxies.Get<T>(id); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_Could_not_create_INeuronProxies_prox(_logger, ex, FormatNeuronLabel(id));
                return null;
            }
        }

        try { return SiloNeurons.Get<T>(_services, id); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_Could_not_create_SiloNeurons_proxy_f(_logger, ex, FormatNeuronLabel(id));
            return null;
        }
    }

    private IDisposable? EnterKernelReadScope(BrainId brain)
    {
        if (_services.GetService<ICallerAmbient>() is { Current: { } current } && current.Brain == brain)
        {
            return null;
        }

        var edge = _services.GetService<EdgeAuthority>();
        return edge?.Enter(edge.Module("kernel.brain-telemetry", brain));
    }

    private (string ReplicaStatus, string ActiveReplica) ResolveReplicaTelemetry()
    {
        var config = _services.GetService<IConfiguration>();
        var rawActive = config?["IntoChatOS:Kernel:ReplicaId"] ?? config?["IntoChatOS:Kernel:Instance"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Kernel__Instance");
        var activeReplica = NormalizeReplicaLabel(rawActive, "os-a");
        if (config?["IntoChatOS:Kernel:ReplicaStatus"] is { Length: > 0 } explicitStatus)
        {
            return (explicitStatus.Trim(), activeReplica);
        }

        var replicas = CollectReplicaLabels(config, activeReplica);
        return (string.Join(',', replicas.Distinct(StringComparer.Ordinal).Select(static r => $"{r}:ready")), activeReplica);
    }

    private static List<string> CollectReplicaLabels(IConfiguration? config, string activeReplica)
    {
        var replicas = new List<string>();
        if (config?.GetSection("IntoChatOS:Kernel:Replicas") is { } section)
        {
            foreach (var child in section.GetChildren())
            {
                if (!string.IsNullOrWhiteSpace(child.Value)) { replicas.Add(NormalizeReplicaLabel(child.Value, activeReplica)); }
            }
        }

        if (replicas.Count == 0 && config?["IntoChatOS:Kernel:Replicas"] is { Length: > 0 } csv)
        {
            foreach (var item in csv.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                replicas.Add(NormalizeReplicaLabel(item, activeReplica));
            }
        }

        if (replicas.Count == 0) { replicas.Add(activeReplica); }
        return replicas;
    }

    private static string NormalizeReplicaLabel(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return fallback; }
        var trimmed = raw.Trim();
        return trimmed.Length == 1 && char.IsAsciiLetterLower(trimmed[0]) ? $"os-{trimmed}" : trimmed;
    }
}
