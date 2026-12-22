using System.Globalization;
using DigitalBrain;
using IntoChat.CiRunners;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Aspire.Screens;

internal static class AspireAppObservatoryReader
{
    public static async Task<AspireObservatorySnapshot> ReadAsync(
        AspireApp app,
        AspireObservatorySnapshot baseline,
        IConfiguration? configuration,
        IPinVaultStatusReader? pinVaultReader,
        ICompartmentSlotPool? compartmentPool,
        BrainResonanceCoordinator? resonance,
        TimeProvider clock,
        ILogger logger,
        CancellationToken ct)
    {
        var gi = await ReadScorecardAsync(app, baseline, resonance, logger);
        var pin = await ReadPinVaultAsync(pinVaultReader, logger, ct);
        var pool = await ReadCompartmentPoolAsync(compartmentPool, logger, ct);
        var (activeReplica, replicaStatus) = await ResolveReplicaTelemetryAsync(app, configuration, logger);
        var (heads, recompiles, latestVer, receipts) = await ResolveBrainGiAsync(app, logger, ct);
        var (ciReachable, ciPaused, ciUnlocked, ciPods, ciTiers) = await ResolveCiRunnersAsync(app, logger, ct);
        return new AspireObservatorySnapshot(
            gi.S1, gi.FractalDim, gi.Rules, gi.Knots, gi.GateMs, pin.Status, pin.Unlocked, pin.Total,
            pool.Active, pool.Parked, pool.RamUsedMb, pool.RamLimitMb, pool.CpuLimit, pool.Connected,
            activeReplica, replicaStatus, clock.GetUtcNow(), heads, recompiles, latestVer, receipts,
            ciReachable, ciPaused, ciUnlocked, ciPods, ciTiers);
    }

    private static async Task<(double S1, double FractalDim, int Rules, int Knots, double GateMs)> ReadScorecardAsync(
        AspireApp app, AspireObservatorySnapshot b, BrainResonanceCoordinator? resonance, ILogger logger)
    {
        if (resonance is null) { return (b.System1OffloadPercent, b.FractalDimension, b.PromotedRuleCount, b.KnotCount, b.MeanGateLatencyMs); }
        try
        {
            var brain = app.TryBrainIdOrDefault();
            var sc = await resonance.HostFor(brain).GetReadinessScorecard(brain);
            return (sc.System1OffloadPercent, sc.FractalDimension, sc.PromotedRuleCount, sc.KnotCount, sc.LastFastPathLatencyMs);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            app.LogOptionalSourceFailure(logger, "scorecard", ex);
            return (b.System1OffloadPercent, b.FractalDimension, b.PromotedRuleCount, b.KnotCount, b.MeanGateLatencyMs);
        }
    }

    private static async Task<(string Status, int Unlocked, int Total)> ReadPinVaultAsync(IPinVaultStatusReader? reader, ILogger logger, CancellationToken ct)
    {
        if (reader is null) { return ("Unavailable", 0, 0); }
        try
        {
            var snap = await reader.ReadAsync(ct);
            var total = snap.Entries.Length;
            var unlocked = snap.Entries.Count(static e => e.UnlockedInRam);
            var status = total == 0 ? "Empty" : (unlocked > 0 ? "Unlocked" : "Locked");
            return (status, unlocked, total);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional Sovereign Observatory source 'pin-vault' unavailable.");
            return ("Unavailable", 0, 0);
        }
    }

    private static async Task<(int Active, int Parked, double RamUsedMb, double RamLimitMb, double CpuLimit, bool Connected)> ReadCompartmentPoolAsync(
        ICompartmentSlotPool? slotPool, ILogger logger, CancellationToken ct)
    {
        if (slotPool is null) { return (0, 0, 0.0, 0.0, 0.0, false); }
        try
        {
            var pool = await slotPool.GetPoolSnapshotAsync(ct: ct);
            return !pool.Connected ? (0, 0, 0.0, 0.0, 0.0, false)
                : (pool.ActiveSlots, pool.ParkedSlots, pool.LiveRamUsedBytes / 1048576.0, pool.PoolRamLimitBytes / 1048576.0, pool.PoolCpuLimitCores ?? 0.0, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Optional Sovereign Observatory source 'operator_pool' unavailable.");
            return (0, 0, 0.0, 0.0, 0.0, false);
        }
    }

    private static async Task<(int HeadCount, int RecompileCount, int LatestVersion, GiTurnReceipt[] RecentReceipts)> ResolveBrainGiAsync(
        AspireApp app, ILogger logger, CancellationToken ct)
    {
        var brainId = app.TryBrainIdOrDefault();
        var (headCount, latestVersion) = await ReadDecisionGateHeadsAsync(app, brainId, logger, ct);
        var receiptsByTurn = new Dictionary<string, GiTurnReceipt>(StringComparer.Ordinal);
        await CollectSessionReceiptsAsync(app, brainId, receiptsByTurn, logger, ct);
        await CollectConversationReceiptsAsync(app, brainId, receiptsByTurn, logger);
        var ordered = receiptsByTurn.Values.OrderBy(static r => r.TimestampUtc).TakeLast(12).ToArray();
        var recompileCount = ordered.Count(static r => r.TriggeredRecompile);
        foreach (var r in ordered) { if (r.AutoCompileVersion > latestVersion) { latestVersion = r.AutoCompileVersion; } }
        return (headCount, recompileCount, latestVersion, ordered);
    }

    private static async Task<(int HeadCount, int LatestVersion)> ReadDecisionGateHeadsAsync(AspireApp app, BrainId brainId, ILogger logger, CancellationToken ct)
    {
        if (app.TryGetContextClass("ai.decision-gate") is null) { return (0, 0); }
        try
        {
            var heads = await app.GetBrainGrain<IDecisionGate>(new NeuronId(brainId, "ai.decision-gate", IDecisionGate.DefaultKey)).ReadHeadsAsync(ct);
            var latest = 0;
            foreach (var h in heads)
            {
                var idx = h.HeadId.LastIndexOf(":v", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0 && int.TryParse(h.HeadId[(idx + 2)..], out var v) && v > latest) { latest = v; }
            }

            return (heads.Length, latest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            app.LogOptionalSourceFailure(logger, "decision-gate", ex);
            return (0, 0);
        }
    }

    private static async Task CollectSessionReceiptsAsync(
        AspireApp app, BrainId brainId, Dictionary<string, GiTurnReceipt> target, ILogger logger, CancellationToken ct)
    {
        if (app.TryGetContextClass("codebase.session") is null) { return; }
        try
        {
            var sessionInfo = await app.GetBrainGrain<ICodebaseSession>(ICodebaseSession.Key(brainId)).State(ct);
            foreach (var r in sessionInfo.RecentGiReceipts ?? []) { target[r.TurnId] = r; }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { app.LogOptionalSourceFailure(logger, "codebase.session", ex); }
    }

    private static async Task CollectConversationReceiptsAsync(AspireApp app, BrainId brainId, Dictionary<string, GiTurnReceipt> target, ILogger logger)
    {
        if (app.TryGetContextClass(IConversation.Type) is null) { return; }
        try
        {
            var view = await app.GetBrainGrain<IConversation>(new NeuronId(brainId, IConversation.Type, "conversations/main")).Read();
            foreach (var said in view.Entries.OfType<Said>())
            {
                if (said.GiReceipt is { } r && !target.ContainsKey(r.TurnId)) { target[r.TurnId] = r; }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { app.LogOptionalSourceFailure(logger, "conversation", ex); }
    }

    private static async Task<(string ActiveReplica, string ReplicaStatus)> ResolveReplicaTelemetryAsync(AspireApp app, IConfiguration? configuration, ILogger logger)
    {
        var rawActive = configuration?["IntoChatOS:Kernel:ReplicaId"] ?? configuration?["IntoChatOS:Kernel:Instance"] ?? Environment.GetEnvironmentVariable("IntoChatOS__Kernel__Instance");
        var configuredStatus = configuration?["IntoChatOS:Kernel:ReplicaStatus"];
        if (!string.IsNullOrWhiteSpace(configuredStatus))
        {
            return (string.IsNullOrWhiteSpace(rawActive) ? "os-a" : rawActive.Trim().ToLowerInvariant(), configuredStatus.Trim());
        }

        return await ReadLiveReplicaTelemetryAsync(app, rawActive, logger);
    }

    private static async Task<(string ActiveReplica, string ReplicaStatus)> ReadLiveReplicaTelemetryAsync(AspireApp app, string? rawActive, ILogger logger)
    {
        if (app.OptionalAspire() is not { } aspire) { return ("Unavailable", "Unavailable"); }
        try
        {
            var resources = await aspire.Resources();
            if (!resources.Connected || resources.Items.Length == 0) { return ("Unavailable", "Unavailable"); }
            var parts = resources.Items
                .Where(static r => string.Equals(r.Name, "os-a", StringComparison.OrdinalIgnoreCase) || string.Equals(r.Name, "os-b", StringComparison.OrdinalIgnoreCase))
                .Select(static r => { var i = r.Instances.FirstOrDefault(); return $"{r.Name.ToLowerInvariant()}:{i?.Health ?? i?.State ?? "Unknown"}"; })
                .ToList();
            return parts.Count > 0 ? (string.IsNullOrWhiteSpace(rawActive) ? "os-a" : rawActive.Trim().ToLowerInvariant(), string.Join(',', parts)) : ("Unavailable", "Unavailable");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { app.LogOptionalSourceFailure(logger, "aspire-resources", ex); return ("Unavailable", "Unavailable"); }
    }

    private static async Task<(bool Reachable, bool Paused, bool TokenUnlocked, int ActivePods, string TiersSummary)> ResolveCiRunnersAsync(AspireApp app, ILogger logger, CancellationToken ct)
    {
        if (app.OptionalCiRunners() is not { } pool) { return (false, false, false, 0, "little:0/2 · big:0/1 · mega:0/1"); }
        try
        {
            var snap = await pool.Status(ct);
            var activePods = snap.Pods.Count(static p => p.State is CiRunnerPodState.RunningJob or CiRunnerPodState.Booting);
            var tierParts = snap.Tiers.Select(static t => string.Create(CultureInfo.InvariantCulture, $"{t.Tier.ToString().ToLowerInvariant()}:{t.ActivePods}/{t.ConfiguredSlots}"));
            return (snap.DaemonReachable, snap.Paused, snap.TokenUnlockedInRam, activePods, string.Join(" · ", tierParts));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { app.LogOptionalSourceFailure(logger, "ci-runners", ex); return (false, false, false, 0, "little:0/2 · big:0/1 · mega:0/1"); }
    }
}
