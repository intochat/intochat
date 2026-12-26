using IDecisionGate = IntoChat.Sdk.AI.Resonance.IDecisionGate;
using GiTurnReceipt = IntoChat.Sdk.AI.Resonance.GiTurnReceipt;
using System.Globalization;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.AI.Knowledge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Aspire.Screens;

internal static class AspireAppObservatoryReader
{
    public static async Task<AspireObservatorySnapshot> ReadAsync(
        AspireApp app,
        AspireObservatorySnapshot baseline,
        IConfiguration? configuration,
        TimeProvider clock,
        ILogger logger,
        CancellationToken ct)
    {
        var gi = (S1: baseline.System1OffloadPercent, FractalDim: baseline.FractalDimension, Rules: baseline.PromotedRuleCount, Knots: baseline.KnotCount, GateMs: baseline.MeanGateLatencyMs);
        var (activeReplica, replicaStatus) = await ResolveReplicaTelemetryAsync(app, configuration, logger);
        var (heads, recompiles, latestVer, receipts) = await ResolveBrainGiAsync(app, logger, ct);
        return new AspireObservatorySnapshot(
            gi.S1, gi.FractalDim, gi.Rules, gi.Knots, gi.GateMs, "Unavailable", 0, 0,
            0, 0, 0.0, 0.0, 0.0, false,
            activeReplica, replicaStatus, clock.GetUtcNow(), heads, recompiles, latestVer, receipts,
            false, false, false, 0, "little:0/2 · big:0/1 · mega:0/1");
    }

    private static async Task<(int HeadCount, int RecompileCount, int LatestVersion, GiTurnReceipt[] RecentReceipts)> ResolveBrainGiAsync(
        AspireApp app, ILogger logger, CancellationToken ct)
    {
        var brainId = app.TryBrainIdOrDefault();
        var (headCount, latestVersion) = await ReadDecisionGateHeadsAsync(app, brainId, logger, ct);
        var receiptsByTurn = new Dictionary<string, GiTurnReceipt>(StringComparer.Ordinal);
        await CollectConversationReceiptsAsync(app, receiptsByTurn, logger, ct);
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

    private static Task CollectConversationReceiptsAsync(AspireApp app, Dictionary<string, GiTurnReceipt> target, ILogger logger, CancellationToken ct)
    {
        _ = app;
        _ = target;
        _ = logger;
        _ = ct;
        return Task.CompletedTask;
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
}
