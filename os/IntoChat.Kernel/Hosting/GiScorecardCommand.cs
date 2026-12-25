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
        var csrPath = home.BrainGraphBCsrPath(options.BrainId);
        _ = options.MasterKeyBase64;

        var nowUtc = TimeProvider.System.GetUtcNow();
        var metrics = new GiScorecardMetrics(0, 1.0, 0, 0, 0, 0, 0, 0, 0, 0);
        var iq = GiScorecardFormula.ComputeCompositeIq(metrics);
        var snapshot = new GiScorecardSnapshot(
            options.BrainId, "local", nowUtc, iq, (int)Math.Round(iq), 0, 0, 0, metrics,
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
