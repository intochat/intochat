/*
# Marketplace
Role: Shell
Shipped: true
Operations: open, refresh, search, set-tab, set-category, select-experience, select-skill, select-file, select-app, open-experience-consent, close-consent, confirm-install-experience, uninstall-experience, install-skill, inhibit-skill, uninstall-skill, publish-skill, share-skill, install-app, update-app, uninstall-app

Marketplace screen for IntoChat OS: browse SHA-verified .intochatskill micro-models, Experiences, and workspace apps, inspect EvalCertificate metrics, [EntityContract] bindings, English .feature BDD specs, C# behavior scripts, and Twin rights, approve SHA-256-locked installs/updates, publish, share over :7443 Mesh, and uninstall cleanly.
*/
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.Mesh;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;

namespace IntoChat.OS.Apps.Marketplace;

/// <summary>
/// Marketplace screen (<c>app.marketplace</c>, also reachable from <c>apps</c> activation): browse <c>.intochatskill</c>
/// micro-models, Experiences, and Apps, inspect <see cref="EvalCertificate"/> metrics, English <c>.feature</c> BDD specs,
/// C# behavior scripts, and <c>[EntityContract]</c> bindings, approve SHA-256-locked installs/updates, publish, share over
/// <c>:7443</c> Mesh, and uninstall/inhibit cleanly.
/// </summary>
[Neuron("app.marketplace")]
[DigitalBrain.Access.OwnerSurface]
[Screen("app.marketplace", Title = "Marketplace", Icon = "store", Category = "Workspace", Dock = 3)]
public sealed partial class MarketplaceApp : AggregateScreen<MarketplaceAppState>, INavigatedTo<MarketplaceNavArgs>
{
    public const string AppName = "marketplace";
    public const string AliasName = "apps";

    static MarketplaceApp()
    {
        RuntimeProtocol.Register(MarketplaceAppJsonContext.Default);
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
    }

    private readonly ILogger _logger;
    private readonly IGrainFactory? _grains;
    private readonly ICapabilitySatisfaction? _satisfaction;
    private readonly IEnumerable<ShippedSkillRegistration>? _shippedSkills;
    private readonly TimeProvider _clock;

    [ActivatorUtilitiesConstructor]
    public MarketplaceApp(
        ILogger<MarketplaceApp> logger,
        IGrainFactory? grains = null,
        ICapabilitySatisfaction? satisfaction = null,
        IEnumerable<ShippedSkillRegistration>? shippedSkills = null,
        TimeProvider? clock = null)
    {
        _logger = logger;
        _grains = grains;
        _satisfaction = satisfaction;
        _shippedSkills = shippedSkills;
        _clock = clock ?? TimeProvider.System;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<MarketplaceApp>(
        AppName,
        "1.0.0",
        description: "Browse SHA-verified Experiences and workspace apps, inspect BDD specs & scripts, and manage installs.",
        operations:
        [
            new("open", "Open Marketplace (pass 'apps' to filter to apps, or an experience id to inspect)."),
            new("refresh", "Refresh Marketplace listings and installed status."),
        ]);

    protected override string Title => "Marketplace";

    public View Render() => PreviewView(State);

    private IMarketplace? MarketplaceDirectory
        => _grains?.GetGrain<IMarketplace>(IMarketplace.Key)
           ?? OptionalSystemNeuron<IMarketplace>("apps.marketplace", "main");
    private IAppStore? AppStore => OptionalBrainNeuron<IAppStore>(IAppStore.Relative);
    private IExperienceStore? ExperienceStore => OptionalBrainNeuron<IExperienceStore>(IExperienceStore.DefaultKey);
    private ISkillMastery? SkillMastery => OptionalBrainNeuron<ISkillMastery>(ISkillMastery.DefaultKey);
    private ISkillPackager? SkillPackager => OptionalBrainNeuron<ISkillPackager>(ISkillPackager.DefaultKey);
    private IInstallationStore? Installations => Context.ClassOf("apps.installations") is not null
        ? Brain.Get<IInstallationStore>(new NeuronId(Id.Brain, "apps.installations", "main"))
        : null;
    private IMesh? MeshDirectory => OptionalBrainNeuron<IMesh>(IMesh.DefaultKey);

    private T? OptionalBrainNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    private T? OptionalSystemNeuron<T>(string neuronType, string key) where T : class
    {
        if (Context.ClassOf(neuronType) is null)
        {
            return null;
        }

        var id = new NeuronId(new BrainId("system"), neuronType, key);
        return Brain.Get<T>(id);
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await RefreshCatalogAsync(State);
    }

    protected override Node Render(MarketplaceAppState state) => MarketplaceViewRenderer.Render(state, this.Controls());

    public async Task OnNavigatedTo(NavigationArrival<MarketplaceNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        ActiveTransition = ViewTransition.Normalize(arrival.Transition);
        var args = arrival.Args ?? new MarketplaceNavArgs();

        var next = State with
        {
            Tab = NormalizeTab(args.Tab ?? (string.Equals(args.Route, AliasName, StringComparison.OrdinalIgnoreCase) ? "apps" : State.Tab)),
            Category = string.IsNullOrWhiteSpace(args.Category) ? State.Category : args.Category.Trim(),
            SearchQuery = args.Query?.Trim() ?? State.SearchQuery,
            Error = null,
        };

        next = await LoadCatalogAsync(next);

        if (!string.IsNullOrWhiteSpace(args.SkillId))
        {
            next = await SelectSkillCoreAsync(next, SkillIdentityMigration.NormalizeId(args.SkillId.Trim()));
        }
        else if (!string.IsNullOrWhiteSpace(args.ExperienceId))
        {
            var canonicalId = SkillIdentityMigration.NormalizeId(args.ExperienceId.Trim());
            next = (next.Skills ?? []).Any(s => string.Equals(s.SkillId, canonicalId, StringComparison.OrdinalIgnoreCase))
                ? await SelectSkillCoreAsync(next, canonicalId)
                : await SelectExperienceCoreAsync(next, args.ExperienceId.Trim(), openConsentSha256: args.Sha256);
        }
        else if (!string.IsNullOrWhiteSpace(args.App) && !string.IsNullOrWhiteSpace(args.Publisher))
        {
            next = await SelectAppCoreAsync(next, args.Publisher.Trim(), args.App.Trim());
        }

        await Show(next);
    }

    [On]
    public async Task Open(MarketplaceOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var token = (request.Input ?? request.View ?? request.Section ?? string.Empty).Trim();
        var next = State with { Error = null };

        if (string.Equals(token, AliasName, StringComparison.OrdinalIgnoreCase))
        {
            next = next with { Tab = "apps" };
        }
        else if (token.StartsWith("installed:", StringComparison.OrdinalIgnoreCase))
        {
            var appName = token["installed:".Length..].Trim();
            next = await LoadCatalogAsync(next with { Tab = "apps" });
            var match = (next.Apps ?? []).FirstOrDefault(a =>
                string.Equals(a.InstalledName, appName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a.Name, appName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                next = await SelectAppCoreAsync(next, match.Publisher, match.Name);
            }
            await Show(next);
            return;
        }
        else if (token.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
        {
            var spec = token["app:".Length..].Split('@', 2)[0];
            var parts = spec.Split('/', 2);
            next = await LoadCatalogAsync(next with { Tab = "apps" });
            if (parts.Length == 2)
            {
                next = await SelectAppCoreAsync(next, parts[0].Trim(), parts[1].Trim());
            }
            await Show(next);
            return;
        }
        else if (token.StartsWith("skill:", StringComparison.OrdinalIgnoreCase))
        {
            var skillId = SkillIdentityMigration.NormalizeId(token["skill:".Length..].Trim());
            next = await LoadCatalogAsync(next with { Tab = "skills" });
            next = await SelectSkillCoreAsync(next, skillId);
            await Show(next);
            return;
        }
        else if (token.StartsWith("experience:", StringComparison.OrdinalIgnoreCase))
        {
            var expId = SkillIdentityMigration.NormalizeId(token["experience:".Length..].Trim());
            next = await LoadCatalogAsync(next with { Tab = "experiences" });
            next = (next.Skills ?? []).Any(s => string.Equals(s.SkillId, expId, StringComparison.OrdinalIgnoreCase))
                ? await SelectSkillCoreAsync(next, expId)
                : await SelectExperienceCoreAsync(next, expId, openConsentSha256: null);
            await Show(next);
            return;
        }
        else if (token.Contains('/', StringComparison.Ordinal))
        {
            var canonicalToken = SkillIdentityMigration.NormalizeId(token);
            next = await LoadCatalogAsync(next);
            next = (next.Skills ?? []).Any(s => string.Equals(s.SkillId, canonicalToken, StringComparison.OrdinalIgnoreCase))
                ? await SelectSkillCoreAsync(next, canonicalToken)
                : await SelectExperienceCoreAsync(next, token, openConsentSha256: null);
            await Show(next);
            return;
        }

        await RefreshCatalogAsync(next);
    }

    [On]
    public Task Refresh(MarketplaceRefresh request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RefreshCatalogAsync(State with { Error = null, Status = "Marketplace refreshed." });
    }

    [On]
    public Task Search(MarketplaceSearch request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { SearchQuery = request.Value?.Trim() ?? string.Empty, Error = null });
    }

    [On]
    public Task SetTab(MarketplaceSetTab request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { Tab = NormalizeTab(request.Tab ?? request.Id), Error = null });
    }

    [On]
    public async Task SelectCatalogItem(MarketplaceSelectCatalogItem request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = request.Id?.Trim();
        if (string.IsNullOrEmpty(id))
        {
            return;
        }

        if (id.StartsWith("marketplace:skill:", StringComparison.OrdinalIgnoreCase))
        {
            var skillId = SkillIdentityMigration.NormalizeId(id["marketplace:skill:".Length..]);
            var next = await SelectSkillCoreAsync(State with { Error = null, ConsentSheet = null, SelectedFile = null }, skillId);
            await Show(next);
            return;
        }

        if (id.StartsWith("marketplace:exp:", StringComparison.OrdinalIgnoreCase))
        {
            var expId = SkillIdentityMigration.NormalizeId(id["marketplace:exp:".Length..]);
            var next = (State.Skills ?? []).Any(s => string.Equals(s.SkillId, expId, StringComparison.OrdinalIgnoreCase))
                ? await SelectSkillCoreAsync(State with { Error = null, ConsentSheet = null, SelectedFile = null }, expId)
                : await SelectExperienceCoreAsync(State with { Error = null, ConsentSheet = null, SelectedFile = null }, expId, openConsentSha256: null);
            await Show(next);
            return;
        }

        if (id.StartsWith("marketplace:app:", StringComparison.OrdinalIgnoreCase))
        {
            var rawApp = id["marketplace:app:".Length..];
            var slash = rawApp.IndexOf('/', StringComparison.Ordinal);
            var publisher = slash >= 0 ? rawApp[..slash] : string.Empty;
            var name = slash >= 0 && slash + 1 < rawApp.Length ? rawApp[(slash + 1)..] : rawApp;
            var next = await SelectAppCoreAsync(State with { Error = null, ConsentSheet = null }, publisher, name);
            await Show(next);
        }
    }

    [On]
    public Task SetCategory(MarketplaceSetCategory request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var category = string.IsNullOrWhiteSpace(request.Category) ? "all" : request.Category.Trim();
        return Show(State with { Category = category, Error = null });
    }

    [On]
    public async Task SelectSkill(MarketplaceSelectSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.SkillId))
        {
            return;
        }

        var next = await SelectSkillCoreAsync(State with { Error = null, ConsentSheet = null, SelectedFile = null }, request.SkillId.Trim());
        await Show(next);
    }

    [On]
    public async Task SelectExperience(MarketplaceSelectExperience request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ExperienceId))
        {
            return;
        }

        var next = await SelectExperienceCoreAsync(State with { Error = null, ConsentSheet = null, SelectedFile = null }, request.ExperienceId.Trim(), openConsentSha256: null);
        await Show(next);
    }

    [On]
    public Task SelectFile(MarketplaceSelectFile request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var chosen = request.Path ?? request.Id;
        return Show(State with { SelectedFile = string.IsNullOrWhiteSpace(chosen) ? null : chosen.Trim() });
    }

    [On]
    public async Task SelectApp(MarketplaceSelectApp request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return;
        }

        var next = await SelectAppCoreAsync(State with { Error = null, ConsentSheet = null }, request.Publisher?.Trim() ?? string.Empty, request.Name.Trim());
        await Show(next);
    }

    [On]
    public async Task OpenExperienceConsent(MarketplaceOpenExperienceConsent request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ExperienceId))
        {
            return;
        }

        var next = await SelectExperienceCoreAsync(State with { Error = null }, request.ExperienceId.Trim(), openConsentSha256: request.ExpectedSha256 ?? string.Empty, forceOpenConsent: true);
        await Show(next);
    }

    [On]
    public Task CloseConsent(MarketplaceCloseConsent request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { ConsentSheet = null, Error = null });
    }

    [On]
    public Task ToggleVerificationDrawer(MarketplaceToggleVerificationDrawer request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { ShowVerificationDrawer = !State.ShowVerificationDrawer });
    }

    [PersonOnly("Installing an Experience requires a signed-in person.")]
    [On]
    public async Task ConfirmInstallExperience(MarketplaceConfirmInstallExperience request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var expId = request.ExperienceId?.Trim() ?? string.Empty;
        var sha = request.ApprovedSha256?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(expId) || string.IsNullOrWhiteSpace(sha))
        {
            await Show(State with { Error = "Experience ID and SHA-256 digest are required to approve installation." });
            return;
        }

        if (ExperienceStore is not { } store)
        {
            await Show(State with { Error = "Experience store is unavailable in this brain." });
            return;
        }

        try
        {
            var outcome = State.SelectedExperience is { Manifest: { } m } selected
                && string.Equals(m.ExperienceId, expId, StringComparison.OrdinalIgnoreCase)
                ? await store.InstallBundle(selected, sha)
                : await store.InstallExperience(expId, sha);

            if (!outcome.Ok)
            {
                await Show(State with { Error = outcome.Message ?? "Experience installation was refused." });
                return;
            }

            var refreshed = await LoadCatalogAsync(State with
            {
                ConsentSheet = null,
                Error = null,
                Status = $"Installed '{expId}' ({outcome.MountedScripts?.Length ?? 0} script(s), {outcome.ActivatedScreens?.Length ?? 0} screen(s)).",
            });
            refreshed = await SelectExperienceCoreAsync(refreshed, expId, openConsentSha256: null);
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "Experience installation failed for '{ExperienceId}'.", expId);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Uninstalling an Experience requires a signed-in person.")]
    [On]
    public async Task UninstallExperience(MarketplaceUninstallExperience request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var expId = request.ExperienceId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(expId))
        {
            return;
        }

        if (ExperienceStore is not { } store)
        {
            await Show(State with { Error = "Experience store is unavailable in this brain." });
            return;
        }

        try
        {
            var removed = await store.UninstallExperience(expId);
            var refreshed = await LoadCatalogAsync(State with
            {
                ConsentSheet = null,
                Error = null,
                Status = removed ? $"Uninstalled '{expId}'." : $"'{expId}' was not installed.",
            });
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "Experience uninstall failed for '{ExperienceId}'.", expId);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Installing a micro-model skill requires a signed-in person.")]
    [On]
    public async Task InstallSkill(MarketplaceInstallSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return;
        }

        var bundle = State.SelectedSkill is { Manifest: { } selectedManifest } && string.Equals(selectedManifest.SkillId, skillId, StringComparison.OrdinalIgnoreCase)
            ? State.SelectedSkill
            : await ReadSkillBundleAsync(skillId);
        if (bundle is null)
        {
            await Show(State with { Error = $"Skill '{skillId}' was not found in the Marketplace." });
            return;
        }

        var approvedSha = string.IsNullOrWhiteSpace(request.ApprovedSha256)
            ? bundle.Sha256
            : request.ApprovedSha256.Trim();

        if (!string.Equals(approvedSha, bundle.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            await Show(State with { Error = $"SHA-256 mismatch for '{skillId}': expected '{bundle.Sha256}', got '{approvedSha}'." });
            return;
        }

        if (SkillMastery is not { } mastery)
        {
            await Show(State with { Error = "SkillMastery neuron is unavailable in this brain." });
            return;
        }

        try
        {
            var report = await mastery.MasterAsync(bundle, approvedSha);
            if (!report.Succeeded)
            {
                await Show(State with
                {
                    Error = report.Error ?? $"Could not install micro-model '{skillId}'.",
                    BoundEntities = report.BoundEntities,
                    MissingEntities = report.MissingEntities,
                });
                return;
            }

            var refreshed = await LoadCatalogAsync(State with
            {
                ConsentSheet = null,
                Error = null,
                BoundEntities = report.BoundEntities,
                MissingEntities = report.MissingEntities,
                Status = $"Mastered '{skillId}' ({report.ActivatedHeads} head(s), {report.ActivatedZettels} zettel(s), {report.ActivatedRules} rule(s)).",
            });
            refreshed = await SelectSkillCoreAsync(refreshed, skillId);
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log_Skill_install_failed(_logger, error, skillId);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Inhibiting a micro-model skill requires a signed-in person.")]
    [On]
    public async Task InhibitSkill(MarketplaceInhibitSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return;
        }

        if (SkillMastery is not { } mastery)
        {
            await Show(State with { Error = "SkillMastery neuron is unavailable in this brain." });
            return;
        }

        try
        {
            var inhibited = await mastery.InhibitAsync(skillId);
            var refreshed = await LoadCatalogAsync(State with
            {
                Error = null,
                Status = inhibited ? $"Inhibited '{skillId}' (-1.0f 1-turn overlay suppression)." : $"'{skillId}' was not active.",
            });
            refreshed = await SelectSkillCoreAsync(refreshed, skillId);
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log_Skill_inhibit_failed(_logger, error, skillId);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Uninstalling a micro-model skill requires a signed-in person.")]
    [On]
    public async Task UninstallSkill(MarketplaceUninstallSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return;
        }

        try
        {
            if (SkillMastery is { } mastery)
            {
                _ = await mastery.InhibitAsync(skillId);
            }

            var removed = Installations is { } store && await store.Remove(CapabilityRef.Parse(skillId));
            var refreshed = await LoadCatalogAsync(State with
            {
                ConsentSheet = null,
                Error = null,
                Status = removed ? $"Uninstalled micro-model '{skillId}' (0 residual pollution)." : $"'{skillId}' was not installed.",
            });
            refreshed = await SelectSkillCoreAsync(refreshed, skillId);
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log_Skill_uninstall_failed(_logger, error, skillId);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Publishing a micro-model skill requires a signed-in person.")]
    [On]
    public async Task PublishSkill(MarketplacePublishSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return;
        }

        if (SkillPackager is not { } packager || MarketplaceDirectory is not { } dir)
        {
            await Show(State with { Error = "SkillPackager or Marketplace directory is unavailable in this brain." });
            return;
        }

        try
        {
            var packed = await packager.PackAsync(skillId, string.IsNullOrWhiteSpace(request.Version) ? "1.0.0" : request.Version.Trim());
            if (!packed.Succeeded || packed.Bundle is null)
            {
                await Show(State with { Error = packed.Error ?? $"Could not pack '{skillId}'." });
                return;
            }

            await dir.UpsertSkill(packed.Bundle);
            var refreshed = await LoadCatalogAsync(State with
            {
                Error = null,
                Status = $"Published signed '{packed.Bundle.Manifest.SkillId}' ({packed.SafetyScan.InspectedBytes} bytes).",
            });
            refreshed = await SelectSkillCoreAsync(refreshed, packed.Bundle.Manifest.SkillId);
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log_Skill_publish_failed(_logger, error, skillId);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Sharing a micro-model skill requires a signed-in person.")]
    [On]
    public async Task ShareSkill(MarketplaceShareSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var skillId = SkillIdentityMigration.NormalizeId(request.SkillId?.Trim() ?? string.Empty);
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return;
        }

        var bundle = State.SelectedSkill is { Manifest: { } selectedManifest } && string.Equals(selectedManifest.SkillId, skillId, StringComparison.OrdinalIgnoreCase)
            ? State.SelectedSkill
            : await ReadSkillBundleAsync(skillId);
        if (bundle is null)
        {
            await Show(State with { Error = $"Skill '{skillId}' was not found in the Marketplace." });
            return;
        }

        try
        {
            var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SkillBundle);
            var wireCas = Convert.ToHexStringLower(SHA256.HashData(payloadBytes));
            var cert = bundle.EvalCertificate;
            var peerId = string.IsNullOrWhiteSpace(request.PeerId)
                ? (State.ShareTargetPeerId ?? "peer-dm")
                : request.PeerId.Trim();

            var card = new MeshSharedSkillCard(
                SkillId: bundle.Manifest.SkillId,
                Publisher: bundle.Manifest.Publisher,
                Title: bundle.Manifest.Title,
                Summary: bundle.Manifest.Summary,
                Version: bundle.Manifest.Version,
                Icon: bundle.Manifest.Icon,
                CompiledHeadCount: bundle.Manifest.CompiledHeadCount,
                ZettelCount: bundle.Manifest.ZettelCount,
                RuleCount: bundle.Manifest.RuleCount,
                HeldOutPassAt1: cert?.HeldOutPassAt1 ?? 0d,
                ExpectedCalibrationError: cert?.ExpectedCalibrationError ?? 0d,
                BundleSizeBytes: payloadBytes.LongLength,
                RequiredEntityContracts: bundle.Manifest.RequiredEntityContracts ?? [],
                Sha256: bundle.Sha256,
                BundleCasHash: wireCas,
                BundleJsonBase64: Convert.ToBase64String(payloadBytes),
                SourcePeerId: Id.Brain.Value,
                SharedAtUtc: _clock.GetUtcNow());

            string statusMsg;
            if (MeshDirectory is { } mesh)
            {
                var receipt = await mesh.ShareSkillToPeer(peerId, card);
                statusMsg = receipt.DeliveredDirect
                    ? $"Shared '{card.SkillId}' directly via :7443 Mesh to '{peerId}' ({receipt.Note})."
                    : $"Prepared verified SkillSharePayload for '{card.SkillId}' -> '{peerId}' (SHA {ShortSha(card.Sha256)}).";
            }
            else
            {
                statusMsg = $"Prepared verified SkillSharePayload for '{card.SkillId}' -> '{peerId}' (SHA {ShortSha(card.Sha256)}).";
            }

            var sharePayload = new SkillSharePayload(
                SkillId: bundle.Manifest.SkillId,
                Publisher: bundle.Manifest.Publisher,
                Title: bundle.Manifest.Title,
                Summary: bundle.Manifest.Summary,
                Version: bundle.Manifest.Version,
                Icon: bundle.Manifest.Icon,
                CompiledHeadCount: bundle.Manifest.CompiledHeadCount,
                ZettelCount: bundle.Manifest.ZettelCount,
                RuleCount: bundle.Manifest.RuleCount,
                HeldOutPassAt1: cert?.HeldOutPassAt1 ?? 0d,
                RequiredEntityContracts: bundle.Manifest.RequiredEntityContracts ?? [],
                Sha256: bundle.Sha256);
            _ = JsonSerializer.Serialize(sharePayload, MarketplaceContractsJson.Default.SkillSharePayload);

            var updatedCards = (State.SharedSkillCards ?? [])
                .Where(c => !string.Equals(c.SkillId, card.SkillId, StringComparison.OrdinalIgnoreCase))
                .Prepend(card)
                .ToArray();

            var refreshed = await LoadCatalogAsync(State with
            {
                Error = null,
                SharedSkillCards = updatedCards,
                ShareTargetPeerId = peerId,
                Status = statusMsg,
            });
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log_Skill_share_failed(_logger, error, skillId);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Installing an app requires a signed-in person.")]
    [On]
    public async Task InstallApp(MarketplaceInstallApp request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var publisher = request.Publisher?.Trim() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || AppStore is not { } store)
        {
            return;
        }

        try
        {
            var consent = request.ConsentDigest ?? AppConsent.Of(null);
            var outcome = await store.Install(new AppInstallRequest(new AppRef(publisher, name), consent, Guid.NewGuid()));
            if (outcome.Status == AppInstallStatus.NeedsConsent)
            {
                var reqs = outcome.Requires ?? new AppRequirements();
                var rights = (reqs.Capabilities ?? [])
                    .Concat(reqs.SemanticTypes ?? [])
                    .Concat(reqs.Connectors ?? [])
                    .Concat(reqs.Secrets ?? [])
                    .ToArray();
                await Show(State with
                {
                    ConsentSheet = new MarketplaceConsentSheet(
                        Kind: "app",
                        TargetId: name,
                        Title: State.SelectedApp?.Title ?? name,
                        Publisher: publisher,
                        Version: State.SelectedApp?.LatestVersion ?? "1.0.0",
                        ApprovedToken: AppConsent.Of(reqs),
                        RequiredRights: rights,
                        ScriptIds: [],
                        ScreenKeys: [name],
                        OwnerRuleCount: 0),
                    Error = null,
                });
                return;
            }

            if (!outcome.Ok)
            {
                await Show(State with { Error = outcome.Message ?? "App installation was refused." });
                return;
            }

            var refreshed = await LoadCatalogAsync(State with
            {
                ConsentSheet = null,
                Error = null,
                Status = $"Installed '{outcome.InstalledName ?? name}'.",
            });
            refreshed = await SelectAppCoreAsync(refreshed, publisher, name);
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "App install failed for '{Publisher}/{App}'.", publisher, name);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Updating an app requires a signed-in person.")]
    [On]
    public async Task UpdateApp(MarketplaceUpdateApp request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var installedName = request.InstalledName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(installedName) || AppStore is not { } store)
        {
            return;
        }

        try
        {
            var outcome = await store.Update(new UpdateRequest(installedName, request.ConsentDigest));
            if (outcome.Status == AppInstallStatus.NeedsConsent)
            {
                var reqs = outcome.Latest ?? outcome.Requires ?? new AppRequirements();
                var added = outcome.Requires ?? reqs;
                var rights = (added.Capabilities ?? [])
                    .Concat(added.SemanticTypes ?? [])
                    .Concat(added.Connectors ?? [])
                    .Concat(added.Secrets ?? [])
                    .ToArray();
                await Show(State with
                {
                    ConsentSheet = new MarketplaceConsentSheet(
                        Kind: "app-update",
                        TargetId: installedName,
                        Title: State.SelectedApp?.Title ?? installedName,
                        Publisher: State.SelectedApp?.Publisher ?? string.Empty,
                        Version: State.SelectedApp?.LatestVersion ?? "1.0.0",
                        ApprovedToken: AppConsent.Of(reqs),
                        RequiredRights: rights,
                        ScriptIds: [],
                        ScreenKeys: [installedName],
                        OwnerRuleCount: 0,
                        IsUpdate: true),
                    Error = null,
                });
                return;
            }

            if (!outcome.Ok)
            {
                await Show(State with { Error = outcome.Message ?? "App update was refused." });
                return;
            }

            var refreshed = await LoadCatalogAsync(State with
            {
                ConsentSheet = null,
                Error = null,
                Status = $"Updated '{installedName}'.",
            });
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "App update failed for '{App}'.", installedName);
            await Show(State with { Error = error.Message });
        }
    }

    [PersonOnly("Uninstalling an app requires a signed-in person.")]
    [On]
    public async Task UninstallApp(MarketplaceUninstallApp request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequirePersonCaller();
        var installedName = request.InstalledName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(installedName) || AppStore is not { } store)
        {
            return;
        }

        try
        {
            var outcome = await store.Remove(installedName);
            if (!outcome.Ok)
            {
                await Show(State with { Error = outcome.Message ?? "Could not uninstall app." });
                return;
            }

            var refreshed = await LoadCatalogAsync(State with
            {
                ConsentSheet = null,
                Error = null,
                Status = $"Uninstalled '{installedName}'.",
            });
            await Show(refreshed);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogWarning(error, "App uninstall failed for '{App}'.", installedName);
            await Show(State with { Error = error.Message });
        }
    }

    private async Task RefreshCatalogAsync(MarketplaceAppState basis)
        => await Show(await LoadCatalogAsync(basis));

    private async Task<MarketplaceAppState> LoadCatalogAsync(MarketplaceAppState basis)
    {
        ExperienceManifest[] experiences = basis.Experiences ?? [];
        InstalledExperienceRecord[] installedExperiences = basis.InstalledExperiences ?? [];
        GalleryEntry[] apps = basis.Apps ?? [];
        SkillManifest[] skills = basis.Skills ?? [];
        string[] installedSkillIds = basis.InstalledSkillIds ?? [];
        string[] inhibitedSkillIds = basis.InhibitedSkillIds ?? [];
        MeshSharedSkillCard[] sharedCards = basis.SharedSkillCards ?? [];

        if (MarketplaceDirectory is { } dir)
        {
            try { experiences = await dir.ListExperiences(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log_Optional_load_skipped(_logger, error, "ListExperiences"); }

            try { skills = await dir.ListSkills(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log_Optional_load_skipped(_logger, error, "ListSkills"); }
        }

        if (skills.Length == 0 && _shippedSkills is not null)
        {
            skills = [.. _shippedSkills.Select(static s => s.Bundle.Manifest).Where(static m => m is not null)];
        }
        else if (_shippedSkills is not null)
        {
            skills = [.. _shippedSkills.Select(static s => s.Bundle.Manifest).Where(static m => m is not null), .. skills];
        }

        skills = OrderSkills(DeduplicateSkills(skills));
        var skillIdSet = new HashSet<string>(skills.Select(static s => s.SkillId), StringComparer.OrdinalIgnoreCase);
        experiences =
        [
            .. DeduplicateExperiences(experiences)
                .Where(e => !skillIdSet.Contains(SkillIdentityMigration.NormalizeId(e.ExperienceId))),
        ];

        if (ExperienceStore is { } expStore)
        {
            try { installedExperiences = await expStore.ListInstalled(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log_Optional_load_skipped(_logger, error, "ListInstalled"); }
        }

        var mergedInstalledSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mergedInhibitedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var exp in installedExperiences)
        {
            if (exp is not null && !string.IsNullOrWhiteSpace(exp.ExperienceId))
            {
                mergedInstalledSkills.Add(SkillIdentityMigration.NormalizeId(exp.ExperienceId));
            }
        }

        if (Installations is { } installStore)
        {
            try
            {
                var capabilityInstalls = (await installStore.List())
                    .Where(static i => i.Kind is CapabilityKind.Skill or CapabilityKind.Experience)
                    .ToArray();
                foreach (var install in capabilityInstalls)
                {
                    var normId = SkillIdentityMigration.NormalizeId(install.Id.Key);
                    if (string.IsNullOrWhiteSpace(normId))
                    {
                        continue;
                    }

                    mergedInstalledSkills.Add(normId);
                    if (!install.Enabled)
                    {
                        mergedInhibitedSkills.Add(normId);
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException) { Log_Optional_load_skipped(_logger, error, "Installations.List(Skill)"); }
        }

        installedSkillIds = [.. mergedInstalledSkills];
        inhibitedSkillIds = [.. mergedInhibitedSkills];

        if (MeshDirectory is { } mesh)
        {
            try { sharedCards = await mesh.ListSharedSkills(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log_Optional_load_skipped(_logger, error, "Mesh.ListSharedSkills"); }
        }

        if (AppStore is { } store)
        {
            try { apps = [.. await store.List()]; }
            catch (Exception error) when (error is not OperationCanceledException) { Log_Optional_load_skipped(_logger, error, "AppStore.List"); }
        }

        apps = DeduplicateApps(apps);

        return basis with
        {
            Experiences = experiences,
            InstalledExperiences = installedExperiences,
            Apps = apps,
            Skills = skills,
            InstalledSkillIds = installedSkillIds,
            InhibitedSkillIds = inhibitedSkillIds,
            SharedSkillCards = sharedCards,
        };
    }

    private async Task<SkillBundle?> ReadSkillBundleAsync(string skillId)
    {
        var canonical = SkillIdentityMigration.NormalizeId(skillId);
        if (MarketplaceDirectory is { } dir)
        {
            try
            {
                var bundle = await dir.ReadSkill(canonical);
                if (bundle is not null)
                {
                    return bundle;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log_Optional_load_skipped(_logger, error, "ReadSkill");
            }
        }

        return _shippedSkills?
            .Select(static r => r.Bundle)
            .FirstOrDefault(b => b?.Manifest is not null && string.Equals(
                SkillIdentityMigration.NormalizeId(b.Manifest.SkillId),
                canonical,
                StringComparison.OrdinalIgnoreCase));
    }

    private async Task<MarketplaceAppState> SelectSkillCoreAsync(MarketplaceAppState basis, string skillId)
    {
        var bundle = await ReadSkillBundleAsync(skillId);
        if (bundle is null)
        {
            return basis with
            {
                SelectedKind = "skill",
                SelectedId = skillId,
                SelectedSkill = null,
                SelectedExperience = null,
                SelectedApp = null,
                BoundEntities = [],
                MissingEntities = [],
                Error = $"Skill '{skillId}' was not found in the Marketplace.",
            };
        }

        var (bound, missing) = await CheckSkillEntityCompatibilityAsync(bundle.Manifest.RequiredEntityContracts ?? []);
        return basis with
        {
            SelectedKind = "skill",
            SelectedId = bundle.Manifest.SkillId,
            SelectedSkill = bundle,
            SelectedExperience = null,
            SelectedApp = null,
            BoundEntities = bound,
            MissingEntities = missing,
        };
    }

    private async Task<(string[] Bound, string[] Missing)> CheckSkillEntityCompatibilityAsync(string[] requiredContracts)
    {
        if (requiredContracts.Length == 0)
        {
            return ([], []);
        }

        var bound = new List<string>(requiredContracts.Length);
        var missing = new List<string>();
        foreach (var raw in requiredContracts)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var contract = raw.Trim();
            var ok = false;
            if (_satisfaction is not null)
            {
                try
                {
                    ok = await _satisfaction.Satisfied(Id.Brain.Value, contract, CancellationToken.None);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Log_Optional_load_skipped(_logger, error, "CapabilitySatisfaction");
                }
            }

            if (!ok)
            {
                ok = contract switch
                {
                    "entity.docs.official" => Context.ClassOf("ai.entity.docs") is not null || Context.ClassOf("ai.decisions") is not null,
                    "entity.vcs" => Context.ClassOf("workspace.entity.vcs") is not null,
                    "entity.canvas.raster" => Context.ClassOf("workspace.entity.canvas") is not null || Context.ClassOf("artcraft.studio") is not null,
                    _ => Context.ClassOf(contract) is not null,
                };
            }

            if (ok)
            {
                bound.Add(contract);
            }
            else
            {
                missing.Add(contract);
            }
        }

        return ([.. bound], [.. missing]);
    }

    private static SkillManifest[] DeduplicateSkills(SkillManifest[] skills)
    {
        if (skills is not { Length: > 0 })
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<SkillManifest>(skills.Length);
        foreach (var skill in skills)
        {
            if (skill is null || string.IsNullOrWhiteSpace(skill.SkillId))
            {
                continue;
            }

            var canonical = SkillIdentityMigration.NormalizeId(skill.SkillId);
            if (seen.Add(canonical))
            {
                result.Add(string.Equals(canonical, skill.SkillId, StringComparison.Ordinal)
                    ? skill
                    : skill with { SkillId = canonical });
            }
        }

        return [.. result];
    }

    private static ExperienceManifest[] DeduplicateExperiences(ExperienceManifest[] experiences)
    {
        if (experiences is not { Length: > 0 })
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ExperienceManifest>(experiences.Length);
        foreach (var exp in experiences)
        {
            if (exp is null || string.IsNullOrWhiteSpace(exp.ExperienceId))
            {
                continue;
            }

            var canonical = SkillIdentityMigration.NormalizeId(exp.ExperienceId);
            if (seen.Add(canonical))
            {
                result.Add(exp);
            }
        }

        return [.. result];
    }

    private static GalleryEntry[] DeduplicateApps(GalleryEntry[] apps)
    {
        if (apps is not { Length: > 0 })
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<GalleryEntry>(apps.Length);
        foreach (var app in apps)
        {
            if (app is null)
            {
                continue;
            }

            var key = $"{app.Publisher}/{app.Name}";
            if (!string.IsNullOrWhiteSpace(app.Name) && seen.Add(key))
            {
                result.Add(app);
            }
        }

        return [.. result];
    }

    private static SkillManifest[] OrderSkills(SkillManifest[] skills)
    {
        static int Priority(string id) => id.ToLowerInvariant() switch
        {
            "intochat/codebase-guardian" => 0,
            "intochat/senior-csharp-ddd-architect" => 1,
            "intochat/smart-remove-background" => 2,
            "intochat/meeting-zettelkasten" => 3,
            "intochat/sales-icp-qualifier" => 4,
            "intochat/creative-studio" => 5,
            "intochat/remove-background" => 6,
            "intochat/software-engineering" => 7,
            _ => 10,
        };

        return [.. skills.OrderBy(static s => Priority(s.SkillId)).ThenBy(static s => s.Title, StringComparer.OrdinalIgnoreCase)];
    }

    private static string ShortSha(string? sha)
        => string.IsNullOrWhiteSpace(sha) ? "none" : (sha.Length <= 12 ? sha : sha[..12]);

    private async Task<MarketplaceAppState> SelectExperienceCoreAsync(
        MarketplaceAppState basis,
        string experienceId,
        string? openConsentSha256,
        bool forceOpenConsent = false)
    {
        ExperienceBundle? bundle = null;
        if (MarketplaceDirectory is { } dir)
        {
            try { bundle = await dir.ReadExperience(experienceId); }
            catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "Optional ReadExperience skipped."); }
        }

        if (bundle is null)
        {
            return basis with
            {
                SelectedKind = "experience",
                SelectedId = experienceId,
                SelectedExperience = null,
                Error = $"Experience '{experienceId}' was not found in the Marketplace.",
            };
        }

        var installed = (basis.InstalledExperiences ?? []).FirstOrDefault(e =>
            string.Equals(e.ExperienceId, bundle.Manifest.ExperienceId, StringComparison.OrdinalIgnoreCase));
        var isUpdate = installed is not null && !string.Equals(installed.Sha256, bundle.Sha256, StringComparison.OrdinalIgnoreCase);

        MarketplaceConsentSheet? consentSheet = basis.ConsentSheet;
        if (forceOpenConsent || !string.IsNullOrWhiteSpace(openConsentSha256))
        {
            if (!string.IsNullOrWhiteSpace(openConsentSha256)
                && !string.Equals(openConsentSha256.Trim(), bundle.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                return basis with
                {
                    SelectedKind = "experience",
                    SelectedId = bundle.Manifest.ExperienceId,
                    SelectedExperience = bundle,
                    ConsentSheet = null,
                    Error = $"Shared Experience SHA-256 '{openConsentSha256}' does not match Marketplace bundle '{bundle.Sha256}'.",
                };
            }

            consentSheet = new MarketplaceConsentSheet(
                Kind: "experience",
                TargetId: bundle.Manifest.ExperienceId,
                Title: bundle.Manifest.Title,
                Publisher: bundle.Manifest.Publisher,
                Version: bundle.Manifest.Version,
                ApprovedToken: bundle.Sha256,
                RequiredRights: bundle.RequiredContracts,
                ScriptIds: [.. bundle.Scripts.Select(static s => s.ScriptId)],
                ScreenKeys: bundle.ScreenAppKeys,
                OwnerRuleCount: bundle.OwnerRules.Length,
                IsUpdate: isUpdate);
        }

        return basis with
        {
            SelectedKind = "experience",
            SelectedId = bundle.Manifest.ExperienceId,
            SelectedExperience = bundle,
            SelectedApp = null,
            ConsentSheet = consentSheet,
        };
    }

    private async Task<MarketplaceAppState> SelectAppCoreAsync(MarketplaceAppState basis, string publisher, string name)
    {
        AppDetail? detail = null;
        if (AppStore is { } store)
        {
            try { detail = await store.Describe(new AppRef(publisher, name)); }
            catch (Exception error) when (error is not OperationCanceledException) { _logger.LogDebug(error, "Optional AppStore.Describe skipped."); }
        }

        return basis with
        {
            SelectedKind = "app",
            SelectedId = $"{publisher}/{name}",
            SelectedApp = detail,
            SelectedExperience = null,
        };
    }

    private void RequirePersonCaller()
    {
        if (Context.Caller is { Actor: not Actor.Person })
        {
            throw new UnauthorizedAccessException("Marketplace install and uninstall actions require a signed-in person.");
        }
    }

    private static string NormalizeTab(string? tab) => tab?.Trim().ToLowerInvariant() switch
    {
        "skills" or "micro-models" => "skills",
        "experiences" => "experiences",
        "apps" => "apps",
        _ => "all",
    };

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional Marketplace query skipped for '{Operation}'.")]
    private static partial void Log_Optional_load_skipped(ILogger logger, Exception error, string operation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill install failed for '{SkillId}'.")]
    private static partial void Log_Skill_install_failed(ILogger logger, Exception error, string skillId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill inhibit failed for '{SkillId}'.")]
    private static partial void Log_Skill_inhibit_failed(ILogger logger, Exception error, string skillId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill uninstall failed for '{SkillId}'.")]
    private static partial void Log_Skill_uninstall_failed(ILogger logger, Exception error, string skillId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill publish failed for '{SkillId}'.")]
    private static partial void Log_Skill_publish_failed(ILogger logger, Exception error, string skillId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Micro-model skill share failed for '{SkillId}'.")]
    private static partial void Log_Skill_share_failed(ILogger logger, Exception error, string skillId);
}
