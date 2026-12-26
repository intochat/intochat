using IntoChat.Sdk.Sandbox.Marketplace;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Resonance;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;

internal sealed partial class MarketplaceApp
{
    public ISoftwareAllowancePolicy? AllowancePolicy { get; set; }

    private ISoftwareAllowancePolicy? ResolveAllowancePolicy()
        => AllowancePolicy ?? (GrainContext is not null ? ServiceProvider.GetService(typeof(ISoftwareAllowancePolicy)) as ISoftwareAllowancePolicy : null);

    [PersonOnly("Installing a knowledge pack requires a signed-in person.")]
    [On]
    public Task InstallKnowledgePack(MarketplaceInstallKnowledgePack request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var cid = request.PackCid?.Trim() ?? string.Empty;
        return ExecuteCatalogActionAsync(
            async () => await InstallKnowledgePackCoreAsync(cid),
            err => _logger.LogWarning(err, "Knowledge pack install failed for '{PackCid}'.", cid));
    }

    [PersonOnly("Uninstalling a knowledge pack requires a signed-in person.")]
    [On]
    public Task UninstallKnowledgePack(MarketplaceUninstallKnowledgePack request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var cid = request.PackCid?.Trim() ?? string.Empty;
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(cid)) { return null; }
            var installedCids = (State.InstalledKnowledgePackCids ?? [])
                .Where(c => !string.Equals(c, cid, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var removed = installedCids.Length != (State.InstalledKnowledgePackCids?.Length ?? 0);
            if (DecisionGate is { } gate)
            {
                var pack = (State.KnowledgePacks ?? [])
                    .FirstOrDefault(p => string.Equals(p.PackCid.Value, cid, StringComparison.OrdinalIgnoreCase));
                if (pack is not null)
                {
                    await gate.RemoveSkillHeadAsync(pack.Name);
                }
            }

            return await LoadCatalogAsync(State with
            {
                InstalledKnowledgePackCids = installedCids,
                Error = null,
                Status = removed ? $"Uninstalled knowledge pack '{cid}'." : $"Knowledge pack '{cid}' was not installed.",
            });
        }, err => _logger.LogWarning(err, "Knowledge pack uninstall failed for '{PackCid}'.", cid));
    }

    private async Task<MarketplaceAppState?> InstallKnowledgePackCoreAsync(string cid)
    {
        if (string.IsNullOrWhiteSpace(cid)) { return null; }
        var pack = State.SelectedKnowledgePack is { } sel && string.Equals(sel.PackCid.Value, cid, StringComparison.OrdinalIgnoreCase)
            ? sel
            : (MarketplaceDirectory is { } dir ? await dir.ReadKnowledgePack(cid) : null);
        if (pack is null) { return State with { Error = $"Knowledge pack '{cid}' was not found." }; }
        if (ResolveAllowancePolicy() is { } policy && !policy.Allows(pack.Name, pack.SchemaVersion))
        { return State with { Error = $"Knowledge pack '{pack.Name}' ({pack.SchemaVersion}) is not permitted by the organization's software allowance policy." }; }
        if (string.IsNullOrWhiteSpace(pack.CsrBinaryDigest.Value) || pack.PublisherSignature is not { Length: > 0 })
        { return State with { Error = $"Knowledge pack '{pack.Name}' is missing digest or signature." }; }

        PortableKnowledgeGraph? graph = null;
        var slashIndex = pack.Name.IndexOf('/');
        var slug = slashIndex >= 0 ? pack.Name[(slashIndex + 1)..] : pack.Name;
        var packPath = Path.Combine(AppContext.BaseDirectory, "Packs", $"{slug}.json");
        if (File.Exists(packPath))
        {
            var json = await File.ReadAllTextAsync(packPath);
            graph = JsonSerializer.Deserialize(json, GiScorecardJsonContext.Default.PortableKnowledgeGraph);
        }

        var importedCount = 0;
        if (ResonanceField is { } field)
        {
            if (graph is not null)
            {
                importedCount = await field.ImportKnowledgeGraph(graph);
            }
            else
            {
                _ = await field.Observe(new KnotObservation($"pack:{pack.Name}", KnotModality.Text, pack.PackCid.Value, "marketplace", []));
                importedCount = 1;
            }
        }

        var mountedHeads = 0;
        if (DecisionGate is { } gate && graph?.DecisionHeads is { Length: > 0 } heads)
        {
            foreach (var head in heads)
            {
                await gate.MountSkillHeadAsync(graph.PackId, head);
                mountedHeads++;
            }
        }

        var nextCids = (State.InstalledKnowledgePackCids ?? [])
            .Append(cid)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return await LoadCatalogAsync(State with
        {
            InstalledKnowledgePackCids = nextCids,
            SelectedKind = "knowledge-pack",
            SelectedId = cid,
            SelectedKnowledgePack = pack,
            Error = null,
            Status = $"Installed '{pack.Name}' ({importedCount} graph knots, {mountedHeads} decision head(s)).",
        });
    }
}