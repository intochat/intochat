using IntoChat.Software.Marketplace.Contracts.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.AI.Knowledge;
using IDecisionGate = IntoChat.Sdk.AI.Resonance.IDecisionGate;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Marketplace;


[GrainType("app.marketplace")]
[OwnerSurface]
[Screen("app.marketplace", Title = "Marketplace", Icon = "store", Category = "Workspace", Dock = 3)]
internal sealed partial class MarketplaceApp : WorkbenchScreenBase<MarketplaceAppState>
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
    private readonly IEnumerable<BuiltInSkillRegistration>? _shippedSkills;
    private readonly AppInstaller? _appInstaller;

    [ActivatorUtilitiesConstructor]
    public MarketplaceApp(
        [PersistentState("app-marketplace", "brain-state")] IPersistentState<MarketplaceAppState> state,
        ILogger<MarketplaceApp> logger,
        IGrainFactory? grains = null,
        ICapabilitySatisfaction? satisfaction = null,
        IEnumerable<BuiltInSkillRegistration>? shippedSkills = null,
        TimeProvider? clock = null,
        AppInstaller? appInstaller = null)
        : base(state)
    {
        _logger = logger;
        _grains = grains;
        _satisfaction = satisfaction;
        _shippedSkills = shippedSkills;
        _ = clock;
        _appInstaller = appInstaller;
    }

    internal MarketplaceApp(
        ILogger<MarketplaceApp> logger,
        IGrainFactory? grains = null,
        ICapabilitySatisfaction? satisfaction = null,
        IEnumerable<BuiltInSkillRegistration>? shippedSkills = null,
        TimeProvider? clock = null,
        AppInstaller? appInstaller = null)
        : this(new InMemoryPersistentState<MarketplaceAppState>(), logger, grains, satisfaction, shippedSkills, clock, appInstaller)
    {
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<MarketplaceApp>(
        AppName,
        "1.0.0",
        description: "Browse SHA-verified software, knowledge packs, and skills, inspect BDD specs & scripts, and manage installs.",
        operations:
        [
            new("open", "Open Marketplace (pass 'apps' to filter to apps, or a skill id to inspect)."),
            new("refresh", "Refresh Marketplace listings and installed status."),
        ]);

    protected override string Title => "Marketplace";
    public View Render() => PreviewView(State);

    private IMarketplace? MarketplaceDirectory => _grains?.GetGrain<IMarketplace>(IMarketplace.Key) ?? TrySystemNeuron<IMarketplace>("apps.marketplace", "main");
    private IAppStore? AppStore => TryNeuron<IAppStore>(IAppStore.Relative);
    private IntoChat.Sdk.Sandbox.ISoftwareHost? BehaviorHost => TryNeuron<IntoChat.Sdk.Sandbox.ISoftwareHost>(IntoChat.Sdk.Sandbox.ISoftwareHost.DefaultKey);
    private IResonanceField? ResonanceField => TryNeuron<IResonanceField>(IResonanceField.DefaultKey);
    private IDecisionGate? DecisionGate => TryNeuron<IDecisionGate>(IDecisionGate.DefaultKey);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await Show(await LoadCatalogAsync(State));
    }

    protected override Node RenderNode(MarketplaceAppState state) => MarketplaceViewRenderer.Render(state);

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