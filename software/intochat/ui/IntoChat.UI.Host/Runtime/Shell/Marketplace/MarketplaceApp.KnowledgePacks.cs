using IntoChat.Access;
using Microsoft.Extensions.Logging;

namespace IntoChat.Apps.Marketplace;

public sealed partial class MarketplaceApp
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
            Status = $"Installed '{pack.Name}'.",
        });
    }
}
