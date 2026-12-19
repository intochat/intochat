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

[Neuron("app.marketplace")]
[OwnerSurface]
[Screen("app.marketplace", Title = "Marketplace", Icon = "store", Category = "Workspace", Dock = 3)]
public sealed partial class MarketplaceApp : WorkbenchScreenBase<MarketplaceAppState>, INavigatedTo<MarketplaceNavArgs>
{
    public const string AppName = "marketplace";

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

    private IMarketplace? MarketplaceDirectory => _grains?.GetGrain<IMarketplace>(IMarketplace.Key) ?? TrySystemNeuron<IMarketplace>("apps.marketplace", "main");
    private IAppStore? AppStore => TryNeuron<IAppStore>(IAppStore.Relative);
    private IExperienceStore? ExperienceStore => TryNeuron<IExperienceStore>(IExperienceStore.DefaultKey);
    private ISkillMastery? SkillMastery => TryNeuron<ISkillMastery>(ISkillMastery.DefaultKey);
    private ISkillPackager? SkillPackager => TryNeuron<ISkillPackager>(ISkillPackager.DefaultKey);
    private IInstallationStore? Installations => Context.ClassOf("apps.installations") is not null
        ? Brain.Get<IInstallationStore>(new NeuronId(Id.Brain, "apps.installations", "main"))
        : null;
    private IMesh? MeshDirectory => TryNeuron<IMesh>(IMesh.DefaultKey);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await Show(await LoadCatalogAsync(State));
    }

    protected override Node Render(MarketplaceAppState state) => MarketplaceViewRenderer.Render(state, this.Controls());

    public async Task OnNavigatedTo(NavigationArrival<MarketplaceNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        ActiveTransition = ViewTransition.Normalize(arrival.Transition);
        var args = arrival.Args ?? new MarketplaceNavArgs();
        var next = await LoadCatalogAsync(State with
        {
            Tab = NormalizeTab(args.Tab ?? (string.Equals(args.Route, "apps", StringComparison.OrdinalIgnoreCase) ? "apps" : State.Tab)),
            Category = string.IsNullOrWhiteSpace(args.Category) ? State.Category : args.Category.Trim(),
            SearchQuery = args.Query?.Trim() ?? State.SearchQuery,
            Error = null,
        });

        next = await SelectNavTargetAsync(next, args);
        await Show(next);
    }

    [On]
    public async Task Open(MarketplaceOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var token = (request.Input ?? request.View ?? request.Section ?? string.Empty).Trim();
        var next = await OpenTokenAsync(State with { Error = null }, token);
        await Show(next);
    }

    [On]
    public async Task Refresh(MarketplaceRefresh request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await LoadCatalogAsync(State with { Error = null, Status = "Marketplace refreshed." }));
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
        if (string.IsNullOrWhiteSpace(request.Id))
        {
            return;
        }

        await Show(await SelectCompositeItemAsync(State with { Error = null, ConsentSheet = null }, request.Id.Trim()));
    }

    [On]
    public Task SetCategory(MarketplaceSetCategory request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { Category = string.IsNullOrWhiteSpace(request.Category) ? "all" : request.Category.Trim(), Error = null });
    }

    [On]
    public async Task SelectSkill(MarketplaceSelectSkill request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.IsNullOrWhiteSpace(request.SkillId))
        {
            await Show(await SelectSkillCoreAsync(State with { Error = null, ConsentSheet = null, SelectedFile = null }, request.SkillId.Trim()));
        }
    }

    [On]
    public async Task SelectExperience(MarketplaceSelectExperience request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.IsNullOrWhiteSpace(request.ExperienceId))
        {
            await Show(await SelectExperienceCoreAsync(State with { Error = null, ConsentSheet = null, SelectedFile = null }, request.ExperienceId.Trim(), openConsentSha256: null));
        }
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
        if (!string.IsNullOrWhiteSpace(request.Name))
        {
            await Show(await SelectAppCoreAsync(State with { Error = null, ConsentSheet = null }, request.Publisher?.Trim() ?? string.Empty, request.Name.Trim()));
        }
    }

    [On]
    public async Task OpenExperienceConsent(MarketplaceOpenExperienceConsent request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.IsNullOrWhiteSpace(request.ExperienceId))
        {
            await Show(await SelectExperienceCoreAsync(State with { Error = null }, request.ExperienceId.Trim(), openConsentSha256: request.ExpectedSha256 ?? string.Empty, forceOpenConsent: true));
        }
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
}
