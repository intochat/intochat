using DigitalBrain;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Marketplace;

public sealed partial class MarketplaceApp
{
    [On]
    public Task SetSkillFilter(MarketplaceSetSkillFilter request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var filter = request.Filter?.Trim().ToLowerInvariant() switch
        {
            "reactive" => "reactive",
            "micro-model" or "micromodel" => "micro-model",
            "playbook" => "playbook",
            _ => "all",
        };
        return Show(State with { Tab = "skills", SkillFilter = filter, Error = null });
    }

    private async Task<MarketplaceAppState> SelectNavTargetAsync(MarketplaceAppState next, MarketplaceNavArgs args)
    {
        if (!string.IsNullOrWhiteSpace(args.SkillId))
        {
            return await SelectSkillCoreAsync(next, SkillIdentityMigration.NormalizeId(args.SkillId.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(args.ExperienceId))
        {
            var canonicalId = SkillIdentityMigration.NormalizeId(args.ExperienceId.Trim());
            return (next.Skills ?? []).Any(s => string.Equals(s.SkillId, canonicalId, StringComparison.OrdinalIgnoreCase))
                ? await SelectSkillCoreAsync(next, canonicalId)
                : await SelectExperienceCoreAsync(next, args.ExperienceId.Trim(), openConsentSha256: args.Sha256);
        }

        return !string.IsNullOrWhiteSpace(args.App) && !string.IsNullOrWhiteSpace(args.Publisher)
            ? await SelectAppCoreAsync(next, args.Publisher.Trim(), args.App.Trim())
            : next;
    }

    private async Task<MarketplaceAppState> OpenTokenAsync(MarketplaceAppState next, string token)
    {
        if (TryMapTabToken(token, out var tab)) { return await LoadCatalogAsync(next with { Tab = tab }); }
        if (token.Contains(':', StringComparison.Ordinal)) { return await OpenPrefixedTokenAsync(next, token); }
        if (token.Contains('/', StringComparison.Ordinal)) { return await SelectSkillOrExperienceAsync(await LoadCatalogAsync(next), token); }
        return await LoadCatalogAsync(next);
    }

    private static bool TryMapTabToken(string token, out string tab)
    {
        tab = token.Trim().ToLowerInvariant() switch
        {
            "apps" => "apps",
            "skills" or "experiences" or "micro-models" => "skills",
            "knowledge packs" or "knowledge-packs" or "knowledgepacks" or "packs" => "knowledge packs",
            _ => string.Empty,
        };
        return tab.Length > 0;
    }

    private async Task<MarketplaceAppState> OpenPrefixedTokenAsync(MarketplaceAppState next, string token)
    {
        if (token.StartsWith("installed:", StringComparison.OrdinalIgnoreCase))
        {
            return await OpenInstalledAppTokenAsync(next, token["installed:".Length..].Trim());
        }
        if (token.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
        {
            var parts = token["app:".Length..].Split('@', 2)[0].Split('/', 2);
            next = await LoadCatalogAsync(next with { Tab = "apps" });
            return parts.Length == 2 ? await SelectAppCoreAsync(next, parts[0].Trim(), parts[1].Trim()) : next;
        }
        if (token.StartsWith("skill:", StringComparison.OrdinalIgnoreCase))
        {
            return await SelectSkillCoreAsync(await LoadCatalogAsync(next with { Tab = "skills" }), SkillIdentityMigration.NormalizeId(token["skill:".Length..].Trim()));
        }
        if (token.StartsWith("experience:", StringComparison.OrdinalIgnoreCase))
        {
            return await SelectSkillOrExperienceAsync(await LoadCatalogAsync(next with { Tab = "skills" }), SkillIdentityMigration.NormalizeId(token["experience:".Length..].Trim()));
        }
        if (token.StartsWith("pack:", StringComparison.OrdinalIgnoreCase))
        {
            return await SelectKnowledgePackCoreAsync(await LoadCatalogAsync(next with { Tab = "knowledge packs" }), token["pack:".Length..].Trim());
        }
        return await LoadCatalogAsync(next);
    }

    private async Task<MarketplaceAppState> OpenInstalledAppTokenAsync(MarketplaceAppState next, string appName)
    {
        next = await LoadCatalogAsync(next with { Tab = "apps" });
        var match = (next.Apps ?? []).FirstOrDefault(a =>
            string.Equals(a.InstalledName, appName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.Name, appName, StringComparison.OrdinalIgnoreCase));
        return match is not null ? await SelectAppCoreAsync(next, match.Publisher, match.Name) : next;
    }

    private async Task<MarketplaceAppState> SelectCompositeItemAsync(MarketplaceAppState basis, string id)
    {
        if (id.StartsWith("marketplace:skill:", StringComparison.OrdinalIgnoreCase))
        {
            return await SelectSkillCoreAsync(basis with { SelectedFile = null }, SkillIdentityMigration.NormalizeId(id["marketplace:skill:".Length..]));
        }

        if (id.StartsWith("marketplace:exp:", StringComparison.OrdinalIgnoreCase))
        {
            return await SelectSkillOrExperienceAsync(basis with { SelectedFile = null }, SkillIdentityMigration.NormalizeId(id["marketplace:exp:".Length..]));
        }

        if (id.StartsWith("marketplace:pack:", StringComparison.OrdinalIgnoreCase))
        {
            return await SelectKnowledgePackCoreAsync(basis, id["marketplace:pack:".Length..].Trim());
        }

        if (id.StartsWith("marketplace:app:", StringComparison.OrdinalIgnoreCase))
        {
            var raw = id["marketplace:app:".Length..];
            var slash = raw.IndexOf('/', StringComparison.Ordinal);
            return await SelectAppCoreAsync(basis, slash >= 0 ? raw[..slash] : string.Empty, slash >= 0 && slash + 1 < raw.Length ? raw[(slash + 1)..] : raw);
        }

        return basis;
    }

    private Task<MarketplaceAppState> SelectSkillOrExperienceAsync(MarketplaceAppState state, string id)
    {
        var canonical = SkillIdentityMigration.NormalizeId(id);
        return (state.Skills ?? []).Any(s => string.Equals(s.SkillId, canonical, StringComparison.OrdinalIgnoreCase))
            ? SelectSkillCoreAsync(state, canonical)
            : SelectExperienceCoreAsync(state, id, openConsentSha256: null);
    }

    private async Task<MarketplaceAppState> SelectSkillCoreAsync(MarketplaceAppState basis, string skillId)
    {
        var bundle = await ReadSkillBundleAsync(skillId);
        if (bundle is null)
        {
            return basis with { SelectedKind = "skill", SelectedId = skillId, SelectedSkill = null, SelectedExperience = null, SelectedApp = null, BoundEntities = [], MissingEntities = [], Error = $"Skill '{skillId}' was not found in the Marketplace." };
        }

        var (bound, missing) = await CheckSkillEntityCompatibilityAsync(bundle.Manifest.RequiredEntityContracts ?? []);
        return basis with { SelectedKind = "skill", SelectedId = bundle.Manifest.SkillId, SelectedSkill = bundle, SelectedExperience = null, SelectedApp = null, BoundEntities = bound, MissingEntities = missing };
    }

    private async Task<(string[] Bound, string[] Missing)> CheckSkillEntityCompatibilityAsync(string[] requiredContracts)
    {
        if (requiredContracts.Length == 0) { return ([], []); }
        var bound = new List<string>(requiredContracts.Length);
        var missing = new List<string>();
        foreach (var raw in requiredContracts.Where(static r => !string.IsNullOrWhiteSpace(r)))
        {
            var contract = raw.Trim();
            if (await IsEntityContractSatisfiedAsync(contract)) { bound.Add(contract); } else { missing.Add(contract); }
        }

        return ([.. bound], [.. missing]);
    }

    private async Task<bool> IsEntityContractSatisfiedAsync(string contract)
    {
        if (_satisfaction is not null)
        {
            try { if (await _satisfaction.Satisfied(Id.Brain.Value, contract, CancellationToken.None)) { return true; } }
            catch (Exception error) when (error is not OperationCanceledException) { LogOptionalSkipped(_logger, error, "CapabilitySatisfaction"); }
        }

        return contract switch
        {
            "entity.docs.official" => Context.ClassOf("ai.entity.docs") is not null || Context.ClassOf("ai.decisions") is not null,
            "entity.vcs" => Context.ClassOf("workspace.entity.vcs") is not null,
            "entity.canvas.raster" => Context.ClassOf("workspace.entity.canvas") is not null || Context.ClassOf("artcraft.studio") is not null,
            _ => Context.ClassOf(contract) is not null,
        };
    }

    private async Task<MarketplaceAppState> SelectExperienceCoreAsync(MarketplaceAppState basis, string experienceId, string? openConsentSha256, bool forceOpenConsent = false)
    {
        ExperienceBundle? bundle = null;
        if (MarketplaceDirectory is { } dir)
        {
            try { bundle = await dir.ReadExperience(experienceId); }
            catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "Optional ReadExperience skipped."); }
        }

        if (bundle is null)
        {
            return basis with { SelectedKind = "experience", SelectedId = experienceId, SelectedExperience = null, Error = $"Experience '{experienceId}' was not found in the Marketplace." };
        }

        var installed = (basis.InstalledExperiences ?? []).FirstOrDefault(e => string.Equals(e.ExperienceId, bundle.Manifest.ExperienceId, StringComparison.OrdinalIgnoreCase));
        var isUpdate = installed is not null && !string.Equals(installed.Sha256, bundle.Sha256, StringComparison.OrdinalIgnoreCase);
        var sheet = basis.ConsentSheet;
        if (forceOpenConsent || !string.IsNullOrWhiteSpace(openConsentSha256))
        {
            if (!string.IsNullOrWhiteSpace(openConsentSha256) && !string.Equals(openConsentSha256.Trim(), bundle.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return basis with { SelectedKind = "experience", SelectedId = bundle.Manifest.ExperienceId, SelectedExperience = bundle, ConsentSheet = null, Error = $"Shared Experience SHA-256 '{openConsentSha256}' does not match Marketplace bundle '{bundle.Sha256}'." };
            }

            sheet = new MarketplaceConsentSheet("experience", bundle.Manifest.ExperienceId, bundle.Manifest.Title, bundle.Manifest.Publisher, bundle.Manifest.Version, bundle.Sha256, bundle.RequiredContracts, [.. bundle.Scripts.Select(static s => s.ScriptId)], bundle.ScreenAppKeys, bundle.OwnerRules.Length, isUpdate);
        }

        return basis with { SelectedKind = "experience", SelectedId = bundle.Manifest.ExperienceId, SelectedExperience = bundle, SelectedApp = null, ConsentSheet = sheet };
    }

    private async Task<MarketplaceAppState> SelectAppCoreAsync(MarketplaceAppState basis, string publisher, string name)
    {
        AppDetail? detail = null;
        if (AppStore is { } store)
        {
            try { detail = await store.Describe(new AppRef(publisher, name)); }
            catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "Optional AppStore.Describe skipped."); }
        }

        return basis with { SelectedKind = "app", SelectedId = $"{publisher}/{name}", SelectedApp = detail, SelectedExperience = null };
    }

    private async Task<MarketplaceAppState> SelectKnowledgePackCoreAsync(MarketplaceAppState basis, string cid)
    {
        var pack = (basis.KnowledgePacks ?? []).FirstOrDefault(p => string.Equals(p.PackCid.Value, cid, StringComparison.OrdinalIgnoreCase));
        if (pack is null && MarketplaceDirectory is { } dir)
        {
            try { pack = await dir.ReadKnowledgePack(cid); }
            catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "Optional ReadKnowledgePack skipped."); }
        }

        return pack is null
            ? basis with { SelectedKind = "knowledge-pack", SelectedId = cid, SelectedKnowledgePack = null, Error = $"Knowledge pack '{cid}' was not found." }
            : basis with { SelectedKind = "knowledge-pack", SelectedId = pack.PackCid.Value, SelectedKnowledgePack = pack, SelectedSkill = null, SelectedExperience = null, SelectedApp = null };
    }

    private static string NormalizeTab(string? tab) => tab?.Trim().ToLowerInvariant() switch
    {
        "knowledge packs" or "knowledge-packs" or "knowledgepacks" or "packs" => "knowledge packs",
        "skills" or "micro-models" or "experiences" => "skills",
        _ => "apps",
    };
}
