/*
# Marketplace
Role: Shell
Shipped: true
Operations: open, refresh, search, set-tab, set-category, select-experience, select-file, select-app, open-experience-consent, close-consent, confirm-install-experience, uninstall-experience, install-app, update-app, uninstall-app

Marketplace screen for IntoChat OS: browse SHA-verified Experiences and workspace apps, inspect English .feature
BDD specs, C# behavior scripts, and Twin rights, approve SHA-256-locked installs/updates, and uninstall cleanly.
*/
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Marketplace;

/// <summary>
/// Marketplace screen (<c>app.marketplace</c>, also reachable from <c>apps</c> activation): browse Experiences and Apps,
/// inspect English <c>.feature</c> BDD specs, C# behavior scripts, and Twin rights, approve SHA-256-locked installs/updates,
/// and uninstall in one click.
/// </summary>
[Neuron("app.marketplace")]
[DigitalBrain.Access.OwnerSurface]
[Screen("app.marketplace", Title = "Marketplace", Icon = "store", Category = "Workspace", Dock = 3)]
public sealed class MarketplaceApp : AggregateScreen<MarketplaceAppState>, INavigatedTo<MarketplaceNavArgs>
{
    public const string AppName = "marketplace";
    public const string AliasName = "apps";

    static MarketplaceApp()
    {
        RuntimeProtocol.Register(MarketplaceAppJsonContext.Default);
        RuntimeProtocol.Register(MarketplaceContractsJson.Default);
    }

    private readonly ILogger<MarketplaceApp>? _logger;
    private readonly global::Orleans.IGrainFactory? _grains;

    public MarketplaceApp() : this(null, null) { }

    [ActivatorUtilitiesConstructor]
    public MarketplaceApp(ILogger<MarketplaceApp>? logger = null, global::Orleans.IGrainFactory? grains = null)
    {
        _logger = logger;
        _grains = grains;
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

    private ILogger Log => _logger ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<MarketplaceApp>.Instance;

    private IMarketplace? MarketplaceDirectory
        => _grains?.GetGrain<IMarketplace>(IMarketplace.Key)
           ?? OptionalSystemNeuron<IMarketplace>("apps.marketplace", "main");
    private IAppStore? AppStore => OptionalBrainNeuron<IAppStore>(IAppStore.Relative);
    private IExperienceStore? ExperienceStore => OptionalBrainNeuron<IExperienceStore>(IExperienceStore.DefaultKey);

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

        if (!string.IsNullOrWhiteSpace(args.ExperienceId))
        {
            next = await SelectExperienceCoreAsync(next, args.ExperienceId.Trim(), openConsentSha256: args.Sha256);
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
        else if (token.StartsWith("experience:", StringComparison.OrdinalIgnoreCase))
        {
            var expId = token["experience:".Length..].Trim();
            next = await LoadCatalogAsync(next with { Tab = "experiences" });
            next = await SelectExperienceCoreAsync(next, expId, openConsentSha256: null);
            await Show(next);
            return;
        }
        else if (token.Contains('/', StringComparison.Ordinal))
        {
            next = await LoadCatalogAsync(next);
            next = await SelectExperienceCoreAsync(next, token, openConsentSha256: null);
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

        if (id.StartsWith("marketplace:exp:", StringComparison.OrdinalIgnoreCase))
        {
            var expId = id["marketplace:exp:".Length..];
            var next = await SelectExperienceCoreAsync(State with { Error = null, ConsentSheet = null, SelectedFile = null }, expId, openConsentSha256: null);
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
            Log.LogWarning(error, "Experience installation failed for '{ExperienceId}'.", expId);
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
            Log.LogWarning(error, "Experience uninstall failed for '{ExperienceId}'.", expId);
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
            Log.LogWarning(error, "App install failed for '{Publisher}/{App}'.", publisher, name);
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
            Log.LogWarning(error, "App update failed for '{App}'.", installedName);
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
            Log.LogWarning(error, "App uninstall failed for '{App}'.", installedName);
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

        if (MarketplaceDirectory is { } dir)
        {
            try { experiences = await dir.ListExperiences(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "Optional ListExperiences skipped."); }
        }

        if (ExperienceStore is { } expStore)
        {
            try { installedExperiences = await expStore.ListInstalled(); }
            catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "Optional ListInstalled skipped."); }
        }

        if (AppStore is { } store)
        {
            try { apps = [.. await store.List()]; }
            catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "Optional AppStore.List skipped."); }
        }

        return basis with
        {
            Experiences = experiences,
            InstalledExperiences = installedExperiences,
            Apps = apps,
        };
    }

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
            catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "Optional ReadExperience skipped."); }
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
            catch (Exception error) when (error is not OperationCanceledException) { Log.LogDebug(error, "Optional AppStore.Describe skipped."); }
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
        "experiences" => "experiences",
        "apps" => "apps",
        _ => "all",
    };
}
