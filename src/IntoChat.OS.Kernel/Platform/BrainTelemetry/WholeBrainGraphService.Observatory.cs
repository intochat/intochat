using System.Globalization;
using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Graph;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using Grpc.Core;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService
{
    private async Task<BrainVizObservatorySummaryProto> BuildObservatorySummaryAsync(
        BrainId brain,
        IntoChat.OS.Modules.AI.Resonance.JarvisReadinessScorecard? scorecard,
        CancellationToken ct)
    {
        if (scorecard is null && _services.GetService<IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator>() is { } coordinator)
        {
            try
            {
                using var resCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                resCts.CancelAfter(TimeSpan.FromMilliseconds(200));
                scorecard = await coordinator.HostFor(brain).GetReadinessScorecard(brain).AsTask().WaitAsync(resCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "Resonance scorecard unavailable during observatory summary read.");
            }
        }

        var pinVaultStatus = "Unavailable";
        if (_services.GetService<PinVaultStatusReader>() is { } pinVaultReader)
        {
            try
            {
                using var pvCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                pvCts.CancelAfter(TimeSpan.FromMilliseconds(200));
                var pvSnapshot = await pinVaultReader.ReadAsync(pvCts.Token).ConfigureAwait(false);
                if (pvSnapshot.Entries.Length > 0)
                {
                    pinVaultStatus = pvSnapshot.Entries.Any(static e => e.UnlockedInRam)
                        ? "Unlocked"
                        : "Locked";
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "PinVaultStatusReader unavailable during observatory summary read.");
            }
        }

        var activeCompartments = 0;
        var parkedCompartments = 0;
        var poolRamUsedMb = 0.0;
        var poolRamLimitMb = 0.0;
        if (_services.GetService<ICompartmentSlotPool>() is { } slotPool)
        {
            try
            {
                using var slotCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                slotCts.CancelAfter(TimeSpan.FromMilliseconds(250));
                var poolSnap = await slotPool.GetPoolSnapshotAsync(ct: slotCts.Token).ConfigureAwait(false);
                if (poolSnap.Connected)
                {
                    activeCompartments = poolSnap.ActiveSlots;
                    parkedCompartments = poolSnap.ParkedSlots;
                    poolRamUsedMb = poolSnap.LiveRamUsedBytes / 1048576.0;
                    poolRamLimitMb = poolSnap.PoolRamLimitBytes / 1048576.0;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "ICompartmentSlotPool unavailable during observatory summary read.");
            }
        }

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

    private (string ReplicaStatus, string ActiveReplica) ResolveReplicaTelemetry()
    {
        var config = _services.GetService<IConfiguration>();
        var isSovereign = IntoChatOSNames.IsSovereignTopology(config?[IntoChatOSNames.TopologyKey]);
        var rawActive = config?["IntoChatOS:Kernel:ReplicaId"]
            ?? config?["IntoChatOS:Kernel:Instance"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Kernel__Instance");
        var activeReplica = NormalizeReplicaLabel(rawActive, fallback: "os-a");

        var explicitStatus = config?["IntoChatOS:Kernel:ReplicaStatus"];
        if (!string.IsNullOrWhiteSpace(explicitStatus))
        {
            return (explicitStatus.Trim(), activeReplica);
        }

        var replicas = new List<string>();
        var replicasSection = config?.GetSection("IntoChatOS:Kernel:Replicas");
        if (replicasSection is not null)
        {
            foreach (var child in replicasSection.GetChildren())
            {
                if (!string.IsNullOrWhiteSpace(child.Value))
                {
                    replicas.Add(NormalizeReplicaLabel(child.Value, fallback: activeReplica));
                }
            }
        }

        if (replicas.Count == 0 && config?["IntoChatOS:Kernel:Replicas"] is { Length: > 0 } csvReplicas)
        {
            foreach (var item in csvReplicas.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                replicas.Add(NormalizeReplicaLabel(item, fallback: activeReplica));
            }
        }

        if (replicas.Count == 0)
        {
            replicas.Add(activeReplica);
        }

        var replicaStatus = string.Join(',', replicas.Distinct(StringComparer.Ordinal).Select(static r => $"{r}:ready"));
        return (replicaStatus, activeReplica);
    }

    private static string NormalizeReplicaLabel(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var trimmed = raw.Trim();
        return trimmed.Length == 1 && char.IsAsciiLetterLower(trimmed[0])
            ? $"os-{trimmed}"
            : trimmed;
    }

}
