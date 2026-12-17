/*
# ArtCraft
Role: Default
Shipped: true
Operations: open, search, switch-mode, ensure-bundle

Pure ArtCraft Suite Hub Launcher presenting all 16 craft studios in four creative disciplines and launching
each studio inside its own independent frameless OS window via IntentKind.OpenWindow.
*/
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.CreativeStudio.Screens;

[Neuron("app.artcraft")]
[OwnerSurface]
[Screen("app.artcraft", Title = "ArtCraft", Icon = "artcraft:artcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class ArtCraftHubScreen : AggregateScreen<CreativeStudioAppState>, INavigatedTo<string>
{
    private readonly ILogger _logger;
    private readonly IEgress? _egress;
    private readonly IArtCraftWebBundleStore? _bundleStore;

    [ActivatorUtilitiesConstructor]
    public ArtCraftHubScreen(
        ILogger<ArtCraftHubScreen> logger,
        IEgress? egress = null,
        IArtCraftWebBundleStore? bundleStore = null)
    {
        _logger = logger;
        _egress = egress;
        _bundleStore = bundleStore;
    }

    public const string AppName = "artcraft";

    public static AppBundle Bundle => AppBundle.FromScreen<ArtCraftHubScreen>(
        AppName,
        "1.0.0",
        description: "ArtCraft Suite Hub Launcher for all 16 standalone creative and productivity studios.",
        operations:
        [
            new("open", "Open the ArtCraft Suite Hub or filter studios by extension or query."),
            new("search", "Filter the 16 ArtCraft studios by name, discipline, or supported extension."),
            new("switch-mode", "Switch between wasm-ui hub view and mcp agent canvas."),
            new("ensure-bundle", "Inspect or download an on-demand studio WASM bundle."),
        ],
        toolbar:
        [
            new("open", Icon: "grid", Label: "All Studios"),
        ]);

    public new CreativeStudioAppState State => base.State;
    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        var hub = ArtCraftCatalog.Get(ArtCraftCatalog.HubId);
        var preferredMode = await CreativeStudioRuntime.ResolvePreferredModeAsync(Context, Brain, _logger);
        if (!string.Equals(State.ActiveStudioId, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(State.ExecutionMode, preferredMode, StringComparison.Ordinal))
        {
            await Show(State with
            {
                ActiveStudioId = ArtCraftCatalog.HubId,
                ExecutionMode = preferredMode,
                WebUrl = hub.StaticWebPath,
                Status = "ArtCraft Suite Hub ready · 16 independent studio windows.",
            });
        }
    }

    public Task OnNavigatedTo(NavigationArrival<string> arrival, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var input = arrival?.Args?.Trim();
        if (string.IsNullOrWhiteSpace(input))
        {
            return Task.CompletedTask;
        }

        return Show(State with
        {
            ActiveStudioId = ArtCraftCatalog.HubId,
            SearchQuery = input,
            Status = $"Filtered ArtCraft studios by '{input}'.",
        });
    }

    [On]
    public Task Open(CreativeStudioOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = request.Input?.Trim() ?? request.Document?.Trim() ?? State.SearchQuery;
        var mode = string.IsNullOrWhiteSpace(request.Mode) ? State.ExecutionMode : CreativeStudioModes.Normalize(request.Mode);
        return Show(State with
        {
            ActiveStudioId = ArtCraftCatalog.HubId,
            ExecutionMode = mode,
            SearchQuery = query ?? string.Empty,
            Status = "ArtCraft Suite Hub ready · Choose any studio to open a standalone OS window.",
        });
    }

    [On]
    public Task Search(CreativeStudioSearch request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { SearchQuery = request.Value ?? string.Empty });
    }

    [On]
    public Task SwitchMode(CreativeStudioSwitchMode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SwitchExecutionMode(CreativeStudioModes.Normalize(request.Mode)));
    }

    [On]
    public async Task EnsureBundle(CreativeStudioEnsureBundle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Show(await CreativeStudioRuntime.EnsureBundleStateAsync(State, request.StudioId, _bundleStore, _egress));
    }

    protected override Node Render(CreativeStudioAppState state)
    {
        var hubState = string.Equals(state.ActiveStudioId, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase)
            ? state
            : state with { ActiveStudioId = ArtCraftCatalog.HubId };
        var mode = CreativeStudioModes.Normalize(hubState.ExecutionMode);
        return mode == CreativeStudioModes.WasmUiMode
            ? CreativeStudioView.RenderNativeHub(hubState, this.Controls(), title: "ArtCraft")
            : CreativeStudioView.RenderMcpStudio(hubState, ArtCraftCatalog.Get(ArtCraftCatalog.HubId), mode);
    }
}
