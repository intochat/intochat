using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Marketplace;

public sealed partial class MarketplaceApp
{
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
            if (string.IsNullOrWhiteSpace(cid) || Installations is not { } store) { return null; }
            var removed = await store.Remove(new CapabilityRef("pack", cid));
            return await LoadCatalogAsync(State with { Error = null, Status = removed ? $"Uninstalled knowledge pack '{cid}'." : $"Knowledge pack '{cid}' was not installed." });
        }, err => _logger.LogWarning(err, "Knowledge pack uninstall failed for '{PackCid}'.", cid));
    }

    private async Task<MarketplaceAppState?> InstallKnowledgePackCoreAsync(string cid)
    {
        if (string.IsNullOrWhiteSpace(cid) || Installations is not { } store) { return null; }
        var pack = State.SelectedKnowledgePack is { } sel && string.Equals(sel.PackCid.Value, cid, StringComparison.OrdinalIgnoreCase)
            ? sel
            : (MarketplaceDirectory is { } dir ? await dir.ReadKnowledgePack(cid) : null);
        if (pack is null) { return State with { Error = $"Knowledge pack '{cid}' was not found." }; }
        if (string.IsNullOrWhiteSpace(pack.CsrBinaryDigest.Value) || pack.PublisherSignature is not { Length: > 0 })
        { return State with { Error = $"Knowledge pack '{pack.Name}' is missing digest or signature." }; }
        _ = await store.Write(new Installation(new CapabilityRef("pack", cid), CapabilityKind.Package, pack.SchemaVersion,
            pack.CsrBinaryDigest.Value, pack.PackCid.Value, CapabilityRequirements.Empty, [], true, _clock.GetUtcNow(), pack.Name, pack.Name));
        return await LoadCatalogAsync(State with { SelectedKind = "knowledge-pack", SelectedId = cid, SelectedKnowledgePack = pack, Error = null, Status = $"Installed '{pack.Name}'." });
    }
}
