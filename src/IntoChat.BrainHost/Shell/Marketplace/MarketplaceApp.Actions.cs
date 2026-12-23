using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Mesh;
using IntoChat.Modules.Apps.Scripts;
using Microsoft.Extensions.Logging;

namespace IntoChat.Apps.Marketplace;

public sealed partial class MarketplaceApp
{
    private async Task ExecuteCatalogActionAsync(Func<Task<MarketplaceAppState?>> action, Action<Exception> logError)
    {
        RequirePersonCaller();
        try { if (await action() is { } next) { await Show(next); } }
        catch (Exception error) when (error is not OperationCanceledException) { logError(error); await Show(State with { Error = error.Message }); }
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
            if (string.IsNullOrWhiteSpace(expId) || string.IsNullOrWhiteSpace(sha)) { return State with { Error = "Experience ID and SHA-256 digest are required to approve installation." }; }
            if (_appInstaller is not { } installer) { return State with { Error = "Experience installer is unavailable in this brain." }; }
            var selectedExp = State.SelectedExperience is { Manifest: { } m } sel && string.Equals(m.ExperienceId, expId, StringComparison.OrdinalIgnoreCase)
                ? sel
                : null;
            var outcome = selectedExp is not null
                ? await installer.InstallExperience(selectedExp, sha, explicitCaller: Context.Caller)
                : await installer.InstallExperience(expId, sha);
            if (!outcome.Ok) { return State with { Error = outcome.Message ?? "Experience installation was refused." }; }

            if (selectedExp is not null)
            {
                if (selectedExp.Scripts is { Length: > 0 } && BehaviorHost is { } host)
                {
                    var mountError = await MountBundleScriptsAsync(host, selectedExp.Scripts, expId);
                    if (mountError is not null) { return State with { Error = mountError }; }
                }

                if (selectedExp.Expertise is { } expPack && (expPack.Zettels is { Length: > 0 } || expPack.Rules is { Length: > 0 }) && ResonanceField is { } field)
                {
                    _ = await field.ImportExperienceExpertise(expPack, $"exp:{expId}");
                }
            }

            var record = new InstalledExperienceRecord(
                expId,
                selectedExp?.Manifest.Publisher ?? string.Empty,
                selectedExp?.Manifest.Version ?? "1.0.0",
                selectedExp?.Manifest.Title ?? expId,
                sha,
                outcome.MountedScripts ?? [],
                outcome.ActivatedScreens ?? [],
                outcome.SeededRuleIds ?? [],
                _clock.GetUtcNow());
            var installed = (State.InstalledExperiences ?? []).Where(e => !string.Equals(e.ExperienceId, expId, StringComparison.OrdinalIgnoreCase)).Append(record).ToArray();
            var refreshed = await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, InstalledExperiences = installed, Status = $"Installed '{State.SelectedExperience?.Manifest.Title ?? expId}' — ready to use." });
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
            if (_appInstaller is not { } installer) { return State with { Error = "Experience installer is unavailable in this brain." }; }
            var existing = (State.InstalledExperiences ?? []).FirstOrDefault(e => string.Equals(e.ExperienceId, expId, StringComparison.OrdinalIgnoreCase));
            var removed = await installer.UninstallExperience(expId, existing, explicitCaller: Context.Caller);
            if (BehaviorHost is { } host)
            {
                removed = await UnmountExperienceScriptsAsync(host, expId, existing?.MountedScripts) || removed;
            }

            var remaining = (State.InstalledExperiences ?? []).Where(e => !string.Equals(e.ExperienceId, expId, StringComparison.OrdinalIgnoreCase)).ToArray();
            return await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, InstalledExperiences = remaining, Status = removed ? $"Uninstalled '{expId}'." : $"'{expId}' was not installed." });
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

            if (bundle.Scripts is { Length: > 0 })
            {
                if (BehaviorHost is not { } host) { return State with { Error = "Behavior host is unavailable in this brain." }; }
                var mountError = await MountBundleScriptsAsync(host, bundle.Scripts, $"skill:{skillId}");
                if (mountError is not null)
                {
                    return State with { Error = mountError, MissingEntities = bundle.Manifest.RequiredEntityContracts ?? [] };
                }
            }
            else if (BehaviorHost is null && _appInstaller is null)
            {
                return State with { Error = "Skill installation host is unavailable in this brain." };
            }

            if (bundle.Expertise is { } expPack && (expPack.Zettels is { Length: > 0 } || expPack.Rules is { Length: > 0 }) && ResonanceField is { } field)
            {
                _ = await field.ImportExperienceExpertise(expPack, $"skill:{skillId}");
            }

            var nextInstalled = (State.InstalledSkillIds ?? []).Where(id => !string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase)).Append(skillId).ToArray();
            var nextInhibited = (State.InhibitedSkillIds ?? []).Where(id => !string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase)).ToArray();
            var refreshed = await LoadCatalogAsync(State with
            {
                ConsentSheet = null,
                Error = null,
                InstalledSkillIds = nextInstalled,
                InhibitedSkillIds = nextInhibited,
                BoundEntities = bundle.Manifest.RequiredEntityContracts ?? [],
                MissingEntities = [],
                Status = $"Installed '{bundle.Manifest.Title}' — ready to use.",
            });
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
            var inhibited = await UnmountSkillScriptsAsync(skillId);
            inhibited = inhibited || (State.InstalledSkillIds ?? []).Any(id => string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase));
            var nextInstalled = (State.InstalledSkillIds ?? []).Where(id => !string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase)).ToArray();
            var nextInhibited = inhibited
                ? (State.InhibitedSkillIds ?? []).Where(id => !string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase)).Append(skillId).ToArray()
                : State.InhibitedSkillIds ?? [];
            var title = State.SelectedSkill?.Manifest.Title ?? skillId;
            var refreshed = await LoadCatalogAsync(State with { Error = null, InstalledSkillIds = nextInstalled, InhibitedSkillIds = nextInhibited, Status = inhibited ? $"Paused '{title}'." : $"'{title}' was not active." });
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
            var removed = await UnmountSkillScriptsAsync(skillId);
            removed = removed
                || (State.InstalledSkillIds ?? []).Any(id => string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase))
                || (State.InhibitedSkillIds ?? []).Any(id => string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase));
            var nextInstalled = (State.InstalledSkillIds ?? []).Where(id => !string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase)).ToArray();
            var nextInhibited = (State.InhibitedSkillIds ?? []).Where(id => !string.Equals(id, skillId, StringComparison.OrdinalIgnoreCase)).ToArray();
            var title = State.SelectedSkill?.Manifest.Title ?? skillId;
            var refreshed = await LoadCatalogAsync(State with { ConsentSheet = null, Error = null, InstalledSkillIds = nextInstalled, InhibitedSkillIds = nextInhibited, Status = removed ? $"Uninstalled '{title}'." : $"'{title}' was not installed." });
            return await SelectSkillCoreAsync(refreshed, skillId);
        }, err => LogSkillUninstallFailed(_logger, err, skillId));
    }

    private async Task<string?> MountBundleScriptsAsync(IBehaviorHost host, ExperienceBehaviorScript[] scripts, string experienceId)
    {
        RequirePersonCaller();
        foreach (var script in scripts)
        {
            if (string.IsNullOrWhiteSpace(script.ScriptId)) { continue; }
            var normalizedId = IScriptCursor.Name(script.ScriptId.Trim());
            var source = script.Source ?? string.Empty;
            var sha = CanonicalSha256.Hex(source);
            var mount = await host.Mount(normalizedId, source, sha, experienceId: experienceId);
            if (!mount.Succeeded)
            {
                return string.Join("; ", mount.Errors);
            }
        }

        return null;
    }

    private async Task<bool> UnmountSkillScriptsAsync(string skillId)
    {
        if (BehaviorHost is not { } host) { return false; }
        var bundle = await ResolveSkillBundleAsync(skillId);
        var scriptIds = bundle?.Scripts?.Where(static s => !string.IsNullOrWhiteSpace(s.ScriptId)).Select(static s => IScriptCursor.Name(s.ScriptId.Trim())).ToArray();
        return await UnmountExperienceScriptsAsync(host, $"skill:{skillId}", scriptIds);
    }

    private async Task<bool> UnmountExperienceScriptsAsync(IBehaviorHost host, string experienceId, IEnumerable<string>? fallbackScriptIds)
    {
        RequirePersonCaller();
        var any = false;
        var mounted = await host.ListMounted();
        foreach (var item in mounted)
        {
            if (string.Equals(item.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase))
            {
                any = await host.Unmount(item.ScriptId) || any;
            }
        }

        if (!any && fallbackScriptIds is not null)
        {
            foreach (var scriptId in fallbackScriptIds)
            {
                if (!string.IsNullOrWhiteSpace(scriptId))
                {
                    any = await host.Unmount(scriptId.Trim()) || any;
                }
            }
        }

        return any;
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
        if (Context.Caller is { } caller && (caller.Actor is not Actor.Person || caller.IsApp || !caller.CanInvokePersonOnly(Id.Brain)))
        {
            throw new UnauthorizedAccessException("Marketplace install and uninstall actions require a signed-in person.");
        }
    }
}
