using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Gallery;

[Neuron("app.gallery")]
[Screen("app.gallery", Title = "UI Kit", Icon = "layout-grid", Category = "Developer")]
public sealed partial class GalleryApp : WorkbenchScreenBase<GalleryState>
{
    public const string AppName = "gallery";

    private static readonly string[] ThreadSlots =
        ["chatThread", GalleryPages.Message, GalleryPages.FailedReply, GalleryPages.CardInChat, GalleryPages.ActivityRow, GalleryPages.Composer, GalleryPages.Empty, GalleryPages.Waiting];

    private readonly ILogger _logger;
    private string _brain = "preview";

    [ActivatorUtilitiesConstructor]
    public GalleryApp(ILogger<GalleryApp> logger) => _logger = logger;

    public static AppBundle Bundle => AppBundle.FromScreen<GalleryApp>(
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
        _brain = Id.Brain.Value;
        await base.OnActivate(cancellationToken);
        await SyncDensityFromSettingsAsync(cancellationToken);
        await FollowControlSlotsAsync();
        await FollowThreadSlotsAsync();
    }

    private async Task FollowControlSlotsAsync()
    {
        await FollowChildrenAsync<IListBoxControl, SelectionChanged>(GalleryPages.Nav, "listBox");
        await FollowChildrenAsync<IButtonControl, Clicked>("control.button");
        await FollowChildrenAsync<ICheckBoxControl, Toggled>("checkBox");
        await FollowChildrenAsync<IToggleSwitchControl, Toggled>("toggleSwitch", GalleryPages.ControlledSwitch);
        await FollowChildrenAsync<IExpanderControl, Expanded>("expander");
        await FollowChildrenAsync<ITabStripControl, SelectionChanged>("tabStrip");
        await FollowChildrenAsync<IComboBoxControl, SelectionChanged>("comboBox", GalleryPages.ModelPicker);
        await FollowChildrenAsync<IFormControl, Submitted>("form");
        await FollowChildrenAsync<ILiveChartControl, ChartChanged>("liveChart", GalleryPages.LiveChart);
        await FollowChildrenAsync<IQueryTableControl, TableChanged>("queryTable", GalleryPages.TableQuery, GalleryPages.InlineTable);
        await FollowChildrenAsync<IQueryTableControl, RowSelected>(GalleryPages.InlineTable);
        await FollowChildrenAsync<IKanbanControl, SelectionChanged>("kanban");
        await FollowChildrenAsync<IKanbanControl, CardMoved>("kanban");
        await FollowChildrenAsync<IStepperControl, SelectionChanged>("stepper");
        await FollowChildrenAsync<ITreeControl, SelectionChanged>("tree");
        await FollowChildrenAsync<ITreeControl, NodeExpanded>("tree");
        await FollowChildrenAsync<ISliderControl, ValueChanged>("slider");
        await FollowChildrenAsync<ISearchBoxControl, Searched>("searchBox");
        await FollowCanvasAndDiffSlotsAsync();
    }

    private async Task FollowCanvasAndDiffSlotsAsync()
    {
        await FollowChildrenAsync<IMarkdrawCanvas, CanvasElementAdded>("canvas");
        await FollowChildrenAsync<IMarkdrawCanvas, CanvasEdgeConnected>("canvas");
        await FollowChildrenAsync<IMarkdrawCanvas, CanvasElementUpdated>("canvas");
        await FollowChildrenAsync<IMarkdrawCanvas, CanvasSceneImported>("canvas");
        await FollowChildrenAsync<IMarkdrawCanvas, CanvasCleared>("canvas");
        await FollowChildrenAsync<IMarkdrawCanvas, SelectionChanged>("canvas");
        await FollowChildrenAsync<IDiffControl, DiffUpdated>("codeDiff");
        await FollowChildrenAsync<IDiffControl, DiffCommentAdded>("codeDiff");
    }

    private async Task FollowThreadSlotsAsync()
    {
        foreach (var thread in ThreadSlots)
        {
            await FollowChild<IChatThreadControl, MessageAppended>(thread);
            await FollowChild<IChatThreadControl, MessageUpdated>(thread);
            await FollowChild<IChatThreadControl, RetryRequested>(thread);
            await FollowChild<IChatThreadControl, Submitted>(thread);
            await FollowChild<IChatThreadControl, StopRequested>(thread);
        }
    }

    [On]
    public Task Open(GalleryOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ShowPage(GalleryPages.Find(request.Page)?.Id ?? GalleryPages.First, State);
    }

    [On]
    public async Task Append(GalleryAppend request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var chart = State.Page switch { "liveChart" => "liveChart", GalleryPages.LiveChart => GalleryPages.LiveChart, _ => null };
        if (chart is null)
        {
            return;
        }

        var number = State.Appended + 1;
        await Show(State with { Appended = number });
        await SendTo(chart, new Append(GalleryPages.Point(number)));
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var logged = Log(changed);
        return SignalChild switch
        {
            GalleryPages.Nav when GalleryPages.Find(changed.Id) is { } page => ShowPage(page.Id, logged),
            GalleryPages.ModelPicker when GalleryPages.Models.Any(model => model.Id == changed.Id) => Show(logged with { Model = changed.Id }),
            _ => Show(logged),
        };
    }

    [On]
    public Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        var logged = Log(toggled);
        return Show(SignalChild == GalleryPages.ControlledSwitch ? logged with { ControlledOn = toggled.IsOn } : logged);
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
        return Show(State.Logged(new GalleryEvent(command.Kind ?? "(example)", command.OriginalSignal ?? "", command.ArgsJson ?? "null", Context.Time.GetUtcNow())));
    }

    [On]
    public Task OnCardMoved(CardMoved moved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        return Show(Log(moved) with { Cards = GalleryPages.Move(State.Cards, moved.CardId, moved.ColumnId, moved.Index) });
    }

    [On] public Task OnExpanded(Expanded expanded) => Show(Log(expanded));
    [On] public Task OnNodeExpanded(NodeExpanded expanded) => Show(Log(expanded));
    [On] public Task OnValueChanged(ValueChanged changed) => Show(Log(changed));
    [On] public Task OnSubmitted(Submitted submitted) => Show(Log(submitted));
    [On] public Task OnChartChanged(ChartChanged changed) => Show(Log(changed));
    [On] public Task OnTableChanged(TableChanged changed) => Show(Log(changed));
    [On] public Task OnRowSelected(RowSelected selected) => Show(Log(selected));
    [On] public Task OnMessageAppended(MessageAppended appended) => Show(Log(appended));
    [On] public Task OnMessageUpdated(MessageUpdated updated) => Show(Log(updated));
    [On] public Task OnRetryRequested(RetryRequested requested) => Show(Log(requested));
    [On] public Task OnStopRequested(StopRequested requested) => Show(Log(requested));
    [On] public Task OnClicked(Clicked clicked) => Show(Log(clicked));
    [On] public Task OnCanvasElementAdded(CanvasElementAdded added) => Show(Log(added));
    [On] public Task OnCanvasEdgeConnected(CanvasEdgeConnected connected) => Show(Log(connected));
    [On] public Task OnCanvasElementUpdated(CanvasElementUpdated updated) => Show(Log(updated));
    [On] public Task OnCanvasSceneImported(CanvasSceneImported imported) => Show(Log(imported));
    [On] public Task OnCanvasCleared(CanvasCleared cleared) => Show(Log(cleared));
    [On] public Task OnDiffUpdated(DiffUpdated updated) => Show(Log(updated));
    [On] public Task OnDiffCommentAdded(DiffCommentAdded added) => Show(Log(added));
    [On] public Task OnSearched(Searched searched) => Show(Log(searched));
}
