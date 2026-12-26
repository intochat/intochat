using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class SkillCliCsrExporter
{
    public static Task<GiExportedExpertisePack?> ExportScopedExpertiseAsync(
        string? homePath, string brainId, string normalizedSkillId, string slug, string? masterKeyBase64, bool isShippedNull, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(homePath) && !isShippedNull) { return Task.FromResult<GiExportedExpertisePack?>(null); }
        var cfgDict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(homePath)) { cfgDict[IntoChatOSNames.HomeKey] = homePath; }
        var home = SovereignHome.Resolve(new ConfigurationBuilder().AddInMemoryCollection(cfgDict).Build());
        if (!File.Exists(home.BrainGraphBCsrPath(brainId))) { return Task.FromResult<GiExportedExpertisePack?>(null); }
        _ = (masterKeyBase64, normalizedSkillId, slug, ct);
        return Task.FromResult<GiExportedExpertisePack?>(null);
    }

    public static GiExportedExpertisePack? MergeExpertise(GiExportedExpertisePack? basePack, GiExportedExpertisePack? extraPack, string sourceTag)
    {
        if (extraPack is null) { return basePack; }
        var zettels = new Dictionary<string, GiExportedZettel>(StringComparer.Ordinal);
        foreach (var z in basePack?.Zettels ?? []) { zettels[z.KnotId] = z; }
        foreach (var z in extraPack.Zettels ?? []) { zettels[z.KnotId] = z; }
        var rules = new Dictionary<string, GiExportedRule>(StringComparer.Ordinal);
        foreach (var r in basePack?.Rules ?? []) { rules[r.RuleId] = r; }
        foreach (var r in extraPack.Rules ?? []) { rules[r.RuleId] = r; }
        return new(sourceTag, Math.Max(basePack?.ExportedAtUnixMs ?? 0L, extraPack.ExportedAtUnixMs), [.. zettels.Values], [.. rules.Values]);
    }
}
