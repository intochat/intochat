using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.Mesh;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Marketplace;

public sealed partial class MarketplaceApp
{
    private async Task ExecuteCatalogActionAsync(Func<Task<MarketplaceAppState?>> action, Action<Exception> logError)
    {
        RequirePersonCaller();
        try
        {
            if (await action() is { } next)
            {
                await Show(next);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logError(error);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Installing an Experience requires a signed-in person.")]
    [On]
    public Task ConfirmInstallExperience(MarketplaceConfirmInstallExperience request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var expId = request.ExperienceId?.Trim() ?? string.Empty;
        var sha = request.ApprovedSha256?.Trim() ?? string.Empty;
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(expId) || string.IsNullOrWhiteSpace(sha))
            {
                return State with { Error = "Experience ID and SHA-256 digest are required to approve installation." };
            }

            if (ExperienceStore is not { } store)
            {
                return State with { Error = "Experience store is unavailable in this brain." };
            }

            var outcome = State.SelectedExperience is { Manifest: { } m } sel && string.Equals(m.ExperienceId, expId, StringComparison.OrdinalIgnoreCase)
                ? await store.InstallBundle(sel, sha) : await store.InstallExperience(expId, sha);
            if (!outcome.Ok)
            {
                return State with { Error = outcome.Message ?? "Experience installation was refused." };
            }

            var refreshed = await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, Status = $"Installed '{State.SelectedExperience?.Manifest.Title ?? expId}' — ready to use." });
            return await SelectExperienceCoreAsync(refreshed, expId, openConsentSha256: null);
        }, err => _logger.LogWarning(err, "Experience installation failed for '{ExperienceId}'.", expId));
    }

    [PersonOnly("Uninstalling an Experience requires a signed-in person.")]
    [On]
    public Task UninstallExperience(MarketplaceUninstallExperience request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var expId = request.ExperienceId?.Trim() ?? string.Empty;
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(expId)) { return null; }
            if (ExperienceStore is not { } store) { return State with { Error = "Experience store is unavailable in this brain." }; }
            var removed = await store.UninstallExperience(expId);
            return await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, Status = removed ? $"Uninstalled '{expId}'." : $"'{expId}' was not installed." });
        }, err => _logger.LogWarning(err, "Experience uninstall failed for '{ExperienceId}'.", expId));
    }

    [PersonOnly("Installing a micro-model skill requires a signed-in person.")]
    [On]
    public Task InstallSkill(MarketplaceInstallSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(skillId)) { return null; }
            var bundle = await ResolveSkillBundleAsync(skillId);
            if (bundle is null) { return State with { Error = $"Skill '{skillId}' was not found in the Marketplace." }; }
            var sha = string.IsNullOrWhiteSpace(request.ApprovedSha256) ? bundle.Sha256 : request.ApprovedSha256.Trim();
            if (!string.Equals(sha, bundle.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return State with { Error = $"SHA-256 mismatch for '{skillId}': expected '{bundle.Sha256}', got '{sha}'." };
            }
            if (SkillMastery is not { } mastery) { return State with { Error = "SkillMastery neuron is unavailable in this brain." }; }

            var report = await mastery.MasterAsync(bundle, sha);
            if (!report.Succeeded)
            {
                return State with { Error = report.Error ?? $"Could not install micro-model '{skillId}'.", BoundEntities = report.BoundEntities, MissingEntities = report.MissingEntities };
            }

            var refreshed = await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, BoundEntities = report.BoundEntities, MissingEntities = report.MissingEntities, Status = $"Installed '{bundle.Manifest.Title}' — ready to use." });
            return await SelectSkillCoreAsync(refreshed, skillId);
        }, err => LogSkillInstallFailed(_logger, err, skillId));
    }

    [PersonOnly("Inhibiting a micro-model skill requires a signed-in person.")]
    [On]
    public Task InhibitSkill(MarketplaceInhibitSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(skillId)) { return null; }
            if (SkillMastery is not { } mastery) { return State with { Error = "SkillMastery neuron is unavailable in this brain." }; }
            var inhibited = await mastery.InhibitAsync(skillId);
            var title = State.SelectedSkill?.Manifest.Title ?? skillId;
            var refreshed = await LoadCatalogAsync(State with { Error = null, Status = inhibited ? $"Paused '{title}'." : $"'{title}' was not active." });
            return await SelectSkillCoreAsync(refreshed, skillId);
        }, err => LogSkillInhibitFailed(_logger, err, skillId));
    }

    [PersonOnly("Uninstalling a micro-model skill requires a signed-in person.")]
    [On]
    public Task UninstallSkill(MarketplaceUninstallSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(skillId)) { return null; }
            if (SkillMastery is { } mastery) { _ = await mastery.InhibitAsync(skillId); }
            var removed = Installations is { } store && await store.Remove(CapabilityRef.Parse(skillId));
            var title = State.SelectedSkill?.Manifest.Title ?? skillId;
            var refreshed = await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, Status = removed ? $"Uninstalled '{title}'." : $"'{title}' was not installed." });
            return await SelectSkillCoreAsync(refreshed, skillId);
        }, err => LogSkillUninstallFailed(_logger, err, skillId));
    }

    [PersonOnly("Publishing a micro-model skill requires a signed-in person.")]
    [On]
    public Task PublishSkill(MarketplacePublishSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(skillId)) { return null; }
            if (SkillPackager is not { } packager || MarketplaceDirectory is not { } dir) { return State with { Error = "SkillPackager or Marketplace directory is unavailable in this brain." }; }
            var packed = await packager.PackAsync(skillId, string.IsNullOrWhiteSpace(request.Version) ? "1.0.0" : request.Version.Trim());
            if (!packed.Succeeded || packed.Bundle is null) { return State with { Error = packed.Error ?? $"Could not pack '{skillId}'." }; }
            await dir.UpsertSkill(packed.Bundle);
            var refreshed = await LoadCatalogAsync(State with { Error = null, Status = $"Published '{packed.Bundle.Manifest.Title}'." });
            return await SelectSkillCoreAsync(refreshed, packed.Bundle.Manifest.SkillId);
        }, err => LogSkillPublishFailed(_logger, err, skillId));
    }

    [PersonOnly("Sharing a micro-model skill requires a signed-in person.")]
    [On]
    public Task ShareSkill(MarketplaceShareSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(skillId)) { return null; }
            var bundle = await ResolveSkillBundleAsync(skillId);
            if (bundle is null) { return State with { Error = $"Skill '{skillId}' was not found in the Marketplace." }; }
            return await ExecuteShareSkillAsync(bundle, request.PeerId);
        }, err => LogSkillShareFailed(_logger, err, skillId));
    }

    private async Task<MarketplaceAppState> ExecuteShareSkillAsync(SkillBundle bundle, string? requestedPeerId)
    {
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SkillBundle);
        var peerId = string.IsNullOrWhiteSpace(requestedPeerId) ? (State.ShareTargetPeerId ?? "peer-dm") : requestedPeerId.Trim();
        var cert = bundle.EvalCertificate;
        var card = new MeshSharedSkillCard(
            bundle.Manifest.SkillId, bundle.Manifest.Publisher, bundle.Manifest.Title, bundle.Manifest.Summary, bundle.Manifest.Version, bundle.Manifest.Icon,
            bundle.Manifest.CompiledHeadCount, bundle.Manifest.ZettelCount, bundle.Manifest.RuleCount, cert?.HeldOutPassAt1 ?? 0d, cert?.ExpectedCalibrationError ?? 0d,
            payloadBytes.LongLength, bundle.Manifest.RequiredEntityContracts ?? [], bundle.Sha256, Convert.ToHexStringLower(SHA256.HashData(payloadBytes)),
            Convert.ToBase64String(payloadBytes), Id.Brain.Value, _clock.GetUtcNow());
        var statusMsg = MeshDirectory is { } mesh && (await mesh.ShareSkillToPeer(peerId, card)).DeliveredDirect
            ? $"Shared '{card.Title}' with '{peerId}'." : $"Ready to share '{card.Title}' with '{peerId}'.";
        var updatedCards = (State.SharedSkillCards ?? []).Where(c => !string.Equals(c.SkillId, card.SkillId, StringComparison.OrdinalIgnoreCase)).Prepend(card).ToArray();
        return await LoadCatalogAsync(State with { Error = null, SharedSkillCards = updatedCards, ShareTargetPeerId = peerId, Status = statusMsg });
    }

    [PersonOnly("Installing an app requires a signed-in person.")]
    [On]
    public Task InstallApp(MarketplaceInstallApp request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pub = request.Publisher?.Trim() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(name) || AppStore is not { } store) { return null; }
            var outcome = await store.Install(new AppInstallRequest(new AppRef(pub, name), request.ConsentDigest ?? AppConsent.Of(null), Guid.NewGuid()));
            if (outcome.Status == AppInstallStatus.NeedsConsent)
            {
                return State with { ConsentSheet = BuildAppConsentSheet("app", name, State.SelectedApp?.Title ?? name, pub, State.SelectedApp?.LatestVersion ?? "1.0.0", outcome.Requires ?? new(), false), Error = null };
            }
            if (!outcome.Ok) { return State with { Error = outcome.Message ?? "App installation was refused." }; }
            var refreshed = await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, Status = $"Installed '{outcome.InstalledName ?? name}'." });
            return await SelectAppCoreAsync(refreshed, pub, name);
        }, err => _logger.LogWarning(err, "App install failed for '{Publisher}/{App}'.", pub, name));
    }

    [PersonOnly("Updating an app requires a signed-in person.")]
    [On]
    public Task UpdateApp(MarketplaceUpdateApp request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var installedName = request.InstalledName?.Trim() ?? string.Empty;
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(installedName) || AppStore is not { } store) { return null; }
            var outcome = await store.Update(new UpdateRequest(installedName, request.ConsentDigest));
            if (outcome.Status == AppInstallStatus.NeedsConsent)
            {
                var reqs = outcome.Latest ?? outcome.Requires ?? new AppRequirements();
                return State with { ConsentSheet = BuildAppConsentSheet("app-update", installedName, State.SelectedApp?.Title ?? installedName, State.SelectedApp?.Publisher ?? string.Empty, State.SelectedApp?.LatestVersion ?? "1.0.0", outcome.Requires ?? reqs, true, AppConsent.Of(reqs)), Error = null };
            }
            return !outcome.Ok
                ? State with { Error = outcome.Message ?? "App update was refused." }
                : await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, Status = $"Updated '{installedName}'." });
        }, err => _logger.LogWarning(err, "App update failed for '{App}'.", installedName));
    }

    [PersonOnly("Uninstalling an app requires a signed-in person.")]
    [On]
    public Task UninstallApp(MarketplaceUninstallApp request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var installedName = request.InstalledName?.Trim() ?? string.Empty;
        return ExecuteCatalogActionAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(installedName) || AppStore is not { } store) { return null; }
            var outcome = await store.Remove(installedName);
            return !outcome.Ok
                ? State with { Error = outcome.Message ?? "Could not uninstall app." }
                : await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, Status = $"Uninstalled '{installedName}'." });
        }, err => _logger.LogWarning(err, "App uninstall failed for '{App}'.", installedName));
    }

    private Task<SkillBundle?> ResolveSkillBundleAsync(string skillId) =>
        State.SelectedSkill is { Manifest: { } m } && string.Equals(m.SkillId, skillId, StringComparison.OrdinalIgnoreCase)
            ? Task.FromResult<SkillBundle?>(State.SelectedSkill)
            : ReadSkillBundleAsync(skillId);

    private static MarketplaceConsentSheet BuildAppConsentSheet(
        string kind, string targetId, string title, string publisher, string version, AppRequirements reqs, bool isUpdate, string? approvedToken = null)
        => new(kind, targetId, title, publisher, version, approvedToken ?? AppConsent.Of(reqs),
            [.. reqs.Capabilities ?? [], .. reqs.SemanticTypes ?? [], .. reqs.Connectors ?? [], .. reqs.Secrets ?? []], [], [targetId], 0, isUpdate);

    private void RequirePersonCaller()
    {
        if (Context.Caller is { Actor: not Actor.Person })
        {
            throw new UnauthorizedAccessException("Marketplace install and uninstall actions require a signed-in person.");
        }
    }
}
