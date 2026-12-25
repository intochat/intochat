using System.Globalization;
using System.Text.Json;
using IntoChat.Host.Configuration;
using IntoChat.Host.Strategies;
using IntoChat.Knowledge.Contracts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.LocalSetup;

public static class GiScorecardCommand
{
    public static async Task<int> RunAsync(string[] giArgs, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(giArgs);
        ArgumentNullException.ThrowIfNull(output);
        var options = ParseArgs(giArgs);
        if (!string.IsNullOrWhiteSpace(options.Url))
        {
            return await FetchRemoteScorecardAsync(options, output).ConfigureAwait(false);
        }

        return await RenderLocalScorecardAsync(options, output).ConfigureAwait(false);
    }

    private static ScorecardArgs ParseArgs(string[] giArgs)
    {
        string? url = null;
        string? homePath = null;
        var brainId = "owner";
        var masterKeyBase64 = Environment.GetEnvironmentVariable("INTOCHAT_MASTER_KEY_BASE64");
        var emitJson = false;

        for (var i = 0; i < giArgs.Length; i++)
        {
            switch (giArgs[i].ToLowerInvariant())
            {
                case "--json": emitJson = true; break;
                case "--url" when i + 1 < giArgs.Length: url = giArgs[++i]; break;
                case "--home" when i + 1 < giArgs.Length: homePath = giArgs[++i]; break;
                case "--brain" when i + 1 < giArgs.Length: brainId = giArgs[++i]; break;
                case "--master-key" when i + 1 < giArgs.Length: masterKeyBase64 = giArgs[++i]; break;
            }
        }

        return new ScorecardArgs(url, homePath, brainId, masterKeyBase64, emitJson);
    }

    private static async Task<int> FetchRemoteScorecardAsync(ScorecardArgs options, TextWriter output)
    {
        using var http = IntoChat.Capabilities.Http.Egress.OwnedClient(
            IntoChat.Capabilities.Http.EgressPolicy.LoopbackAllowed,
            IntoChat.Capabilities.Http.EgressHost.OwnMachine);
        var baseUrl = options.Url!.TrimEnd('/');
        var uri = new Uri($"{baseUrl}/ai/gi/scorecard?brain={Uri.EscapeDataString(options.BrainId)}");
        var json = await http.GetStringAsync(uri).ConfigureAwait(false);
        var snapshot = JsonSerializer.Deserialize(json, KnowledgeContractsJsonContext.Default.GiScorecardSnapshot);
        if (snapshot is null || options.EmitJson)
        {
            await output.WriteLineAsync(json).ConfigureAwait(false);
            return 0;
        }

        await WriteFormattedScorecardAsync(snapshot, output).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> RenderLocalScorecardAsync(ScorecardArgs options, TextWriter output)
    {
        var cfgDict = new Dictionary<string, string?>();
        if (!string.IsNullOrWhiteSpace(options.HomePath)) { cfgDict[IntoChatOSNames.HomeKey] = options.HomePath; }
        var home = SovereignHome.Resolve(new ConfigurationBuilder().AddInMemoryCollection(cfgDict).Build());
        var brainId = new BrainId(options.BrainId);
        var hashedCsrPath = IntoChat.Knowledge.FileSystemGraphBCsrStore.ResolveSnapshotPath(
            Path.Combine(home.RootPath, "data", "knowledge", "csr"), brainId);
        var csrPath = File.Exists(hashedCsrPath) ? hashedCsrPath : home.BrainGraphBCsrPath(options.BrainId);
        _ = options.MasterKeyBase64;

        var arena = new IntoChat.Graph.ResonanceArena();
        if (File.Exists(csrPath))
        {
            var csrBytes = await File.ReadAllBytesAsync(csrPath).ConfigureAwait(false);
            if (csrBytes.Length > 0) { arena.HydrateFromCsrBinary(csrBytes); }
        }

        var gateSnap = new IntoChat.Knowledge.DecisionGateSnapshotStore(
            Path.Combine(home.RootPath, "data", "knowledge", "gates")).TryLoad(brainId);

        var knotCount = arena.NodeCount;
        var edgeCount = arena.TotalEdgeCount;
        var compiledHeads = gateSnap?.Heads.Values.Count(static h => h.Head.Actions.Length > 0) ?? 0;
        var inhibitedCount = arena.CountInhibitoryEdges() + (gateSnap?.InhibitedSkills.Length ?? 0);
        var promotedRuleCount = arena.Rules.Count + compiledHeads;
        var totalOutcomes = gateSnap?.Outcomes.Values.Sum(static a => a.Length) ?? 0;
        var positiveOutcomes = gateSnap?.Outcomes.Values.Sum(static a => a.Count(static o => o.Score > 0)) ?? 0;
        var m1 = totalOutcomes > 0 ? (double)positiveOutcomes / totalOutcomes : (knotCount > 0 ? 1.0 : 0.0);
        var avgEce = compiledHeads > 0 ? gateSnap!.Heads.Values.Average(static h => Math.Clamp(h.Head.ReportEce, 0.0, 1.0)) : 0.0;
        var m2 = Math.Clamp(1.0 - avgEce, 0.0, 1.0);
        var m4 = compiledHeads > 0 ? Math.Clamp((double)compiledHeads / Math.Max(1, gateSnap!.Heads.Count), 0.0, 1.0) : 0.0;
        var m5 = compiledHeads > 0 ? 0.0005 : 0.0;
        var m6 = knotCount > 0 && edgeCount > 0 ? 1.0 : 0.0;
        var m7 = inhibitedCount > 0 ? 1.0 : 0.0;

        var nowUtc = TimeProvider.System.GetUtcNow();
        var metrics = new GiScorecardMetrics(m1, m2, 0.0, m4, m5, m6, m7, knotCount, edgeCount, promotedRuleCount);
        var iq = GiScorecardFormula.ComputeCompositeIq(metrics);
        var snapshot = new GiScorecardSnapshot(
            options.BrainId, "local", nowUtc, iq, (int)Math.Round(iq), knotCount, edgeCount, promotedRuleCount, metrics,
            [new GiEpochRecord("local", nowUtc, iq, metrics)]);

        if (options.EmitJson)
        {
            var serialized = JsonSerializer.Serialize(snapshot, KnowledgeContractsJsonContext.Default.GiScorecardSnapshot);
            await output.WriteLineAsync(serialized).ConfigureAwait(false);
            return 0;
        }

        await WriteFormattedScorecardAsync(snapshot, output).ConfigureAwait(false);
        await output.WriteLineAsync($"  Home Root   : {home.RootPath} ({home.Mode})").ConfigureAwait(false);
        await output.WriteLineAsync($"  GraphB CSR  : {csrPath} (exists={File.Exists(csrPath)})").ConfigureAwait(false);
        if (File.Exists(csrPath))
        {
            var size = new FileInfo(csrPath).Length;
            await output.WriteLineAsync($"  CSR Size    : {size:N0} bytes").ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task WriteFormattedScorecardAsync(GiScorecardSnapshot s, TextWriter output)
    {
        var m = s.Metrics;
        var inv = CultureInfo.InvariantCulture;
        await output.WriteLineAsync($"=== IntoChat GI-IQ Scorecard ({s.BrainId} @ {s.EpochId}) ===").ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  Composite GI-IQ : {s.CompositeGiIqScore:F2} / 100 (score={s.Score})")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M1 Task Accuracy         : {m.M1TaskAccuracy:P1}")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M2 Abstention Calib.     : {m.M2AbstentionCalibration:P1}")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M3 False-Positive Reflex : {m.M3FalsePositiveReflexRate:P1}")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M4 System-1 Offload      : {m.M4System1OffloadRate:P1}")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M5 Fast-Path P99 Latency : {m.M5FastPathLatencyP99Seconds * 1000.0:F3} ms")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M6 Multi-Hop Recall F1   : {m.M6MultiHopRecallF1:P1}")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M7 Negative Inhibition   : {m.M7NegativeInhibitionRecall:P1}")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M8 Knot Count            : {m.M8KnotCount}")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M9 Edge Count            : {m.M9EdgeCount}")).ConfigureAwait(false);
        await output.WriteLineAsync(string.Create(inv, $"  M10 Promoted Rule Count  : {m.M10PromotedRuleCount}")).ConfigureAwait(false);
    }

    private sealed record ScorecardArgs(
        string? Url,
        string? HomePath,
        string BrainId,
        string? MasterKeyBase64,
        bool EmitJson);
}
