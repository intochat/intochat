using DigitalBrain;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public static class GiScorecardCommand
{
    public static async Task<int> RunAsync(string[] giArgs, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(giArgs);
        ArgumentNullException.ThrowIfNull(output);
        var (url, homePath, brainId, masterKeyBase64) = ParseArgs(giArgs);
        if (!string.IsNullOrWhiteSpace(url))
        {
            using var http = new HttpClient();
            var json = await http.GetStringAsync(new Uri(url.TrimEnd('/') + "/ai/gi/scorecard")).ConfigureAwait(false);
            await output.WriteLineAsync(json).ConfigureAwait(false);
            return 0;
        }

        return await RenderLocalScorecardAsync(homePath, brainId, masterKeyBase64, output).ConfigureAwait(false);
    }

    private static (string? Url, string? HomePath, string BrainId, string? MasterKeyBase64) ParseArgs(string[] giArgs)
    {
        string? url = null;
        string? homePath = null;
        var brainId = "owner";
        var masterKeyBase64 = Environment.GetEnvironmentVariable("INTOCHAT_MASTER_KEY_BASE64");
        for (var i = 0; i < giArgs.Length; i++)
        {
            switch (giArgs[i].ToLowerInvariant())
            {
                case "--url" when i + 1 < giArgs.Length: url = giArgs[++i]; break;
                case "--home" when i + 1 < giArgs.Length: homePath = giArgs[++i]; break;
                case "--brain" when i + 1 < giArgs.Length: brainId = giArgs[++i]; break;
                case "--master-key" when i + 1 < giArgs.Length: masterKeyBase64 = giArgs[++i]; break;
            }
        }

        return (url, homePath, brainId, masterKeyBase64);
    }

    private static async Task<int> RenderLocalScorecardAsync(string? homePath, string brainId, string? masterKeyBase64, TextWriter output)
    {
        var cfgDict = new Dictionary<string, string?>();
        if (!string.IsNullOrWhiteSpace(homePath)) { cfgDict[IntoChatOSNames.HomeKey] = homePath; }
        var home = SovereignHome.Resolve(new ConfigurationBuilder().AddInMemoryCollection(cfgDict).Build());
        var csrPath = home.BrainGraphBCsrPath(brainId);
        await output.WriteLineAsync($"=== Jarvis Node-GI Readiness Scorecard ({brainId}) ===").ConfigureAwait(false);
        await output.WriteLineAsync($"  Home Root   : {home.RootPath} ({home.Mode})").ConfigureAwait(false);
        await output.WriteLineAsync($"  GraphB CSR  : {csrPath} (exists={File.Exists(csrPath)})").ConfigureAwait(false);
        if (!File.Exists(csrPath))
        {
            await output.WriteLineAsync("  Status      : Cold start (0 persisted Graph B synapses yet).").ConfigureAwait(false);
            return 0;
        }

        IMasterKeyCustody? custody = !string.IsNullOrWhiteSpace(masterKeyBase64)
            ? new ConfiguredMasterKeyCustody(Convert.FromBase64String(masterKeyBase64))
            : null;
        var coordinator = new BrainResonanceCoordinator(csrStore: new SovereignGraphBCsrStore(home, custody));
        await coordinator.EnsureHydratedAsync(new BrainId(brainId)).ConfigureAwait(false);
        var score = coordinator.GetReadinessScorecard(new BrainId(brainId));
        await WriteMetricsAsync(score, output).ConfigureAwait(false);
        return 0;
    }

    private static async Task WriteMetricsAsync(JarvisReadinessScorecard score, TextWriter output)
    {
        await output.WriteLineAsync($"  Nodes / Edges         : {score.KnotCount:N0} nodes / {score.EdgeCount:N0} synapses").ConfigureAwait(false);
        await output.WriteLineAsync($"  Consolidated Patterns : {score.ConsolidatedPatternCount:N0}").ConfigureAwait(false);
        await output.WriteLineAsync($"  Promoted C# Rules     : {score.PromotedRuleCount:N0} (rejected foils: {score.RejectedPoisonedRuleCount:N0})").ConfigureAwait(false);
        await output.WriteLineAsync($"  Fractal Dimension D_B : {score.FractalDimension:F3} (healthy band [1.20, 1.80])").ConfigureAwait(false);
        await output.WriteLineAsync($"  System-1 Offload %    : {score.System1OffloadPercent:F1}% ({score.System1FastPathHits} S1 / {score.System2TeacherEscalations} S2)").ConfigureAwait(false);
        await output.WriteLineAsync($"  Head Merkle Commit    : {score.HeadMerkleCommitCid ?? "(none)"}").ConfigureAwait(false);
    }
}
