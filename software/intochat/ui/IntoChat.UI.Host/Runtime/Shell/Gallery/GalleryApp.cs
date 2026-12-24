using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Apps.Gallery;

internal interface IGalleryAppGrain : IScreen, IGrainWithStringKey;

[GrainType("app.gallery")]
[Screen("app.gallery", Title = "UI Kit", Icon = "layout-grid", Category = "Developer")]
public sealed partial class GalleryApp : WorkbenchScreenBase<GalleryState>, IGalleryAppGrain
{
    public const string AppName = "gallery";

    private readonly ILogger _logger;

    [ActivatorUtilitiesConstructor]
    public GalleryApp(
        [PersistentState("app-gallery", "brain-state")] IPersistentState<GalleryState> state,
        ILogger<GalleryApp> logger)
        : base(state)
        => _logger = logger;

    public GalleryApp(ILogger<GalleryApp> logger)
        : this(new InMemoryPersistentState<GalleryState>(), logger)
    {
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<GalleryApp>(
        AppName,
        "4.0.0",
        description: "Working prototypes of every control and data node, with a log of the facts they publish.",
        operations:
        [
            new("open", "Show the page the input names: a scenario id or a catalog kind (the first scenario when empty or unknown)."),
            new("append", "Append the next sample point to the live chart the current page shows."),
            new("showcaseCommand", "Log a command a data node example sent (its kind, signal and args)."),
        ],
        sideWidth: 268d,
        toolbar: [new("open", Icon: "widgets", Label: "Home")]);

    public new GalleryState State => base.State;
    protected override string Title => "UI Kit";
    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await SyncDensityFromSettingsAsync(cancellationToken);
    }

    [On]
    public Task Open(GalleryOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ShowPage(GalleryPages.Find(request.Page)?.Id ?? GalleryPages.First, State);
    }

    [On]
    public Task Append(GalleryAppend request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var chart = State.Page switch { "liveChart" => "liveChart", GalleryPages.LiveChart => GalleryPages.LiveChart, _ => null };
        if (chart is null)
        {
            return Task.CompletedTask;
        }

        var number = State.Appended + 1;
        return Show(Log(request) with { Appended = number });
    }

    [On]
    public Task Toggle(GalleryToggle toggle)
    {
        ArgumentNullException.ThrowIfNull(toggle);
        var logged = Log(toggle);
        return Show(logged with { ControlledOn = toggle.IsOn ?? !logged.ControlledOn });
    }

    [On]
    public Task SelectModel(GallerySelectModel selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var logged = Log(selection);
        return selection.Id is { } id && GalleryPages.Models.Any(model => model.Id == id)
            ? Show(logged with { Model = id })
            : Show(logged);
    }

    [On]
    public Task MoveCard(GalleryMoveCard moved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        return Show(Log(moved) with { Cards = GalleryPages.Move(State.Cards, moved.CardId, moved.ColumnId, moved.Index) });
    }

    [On]
    public Task FilterNav(GalleryFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return Show(State with { SearchQuery = filter.Value ?? string.Empty });
    }

    [On]
    public Task ClearEventLog(GalleryClearLog clear)
    {
        ArgumentNullException.ThrowIfNull(clear);
        return Show(State with { Log = [] });
    }

    [On]
    public async Task SetDensity(GallerySetDensity request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalized = NormalizeDensity(request.Density);
        await Show(State with { Density = normalized });
        await ApplyBrainDensityAsync(normalized);
    }

    [On]
    public Task ShowcaseCommand(GalleryShowcaseCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Show(State.Logged(new GalleryEvent(command.Kind ?? "(example)", command.OriginalSignal ?? "", command.ArgsJson ?? "null", Clock.GetUtcNow())));
    }
}
