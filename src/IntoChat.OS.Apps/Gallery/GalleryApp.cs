/*
# UI Gallery
Role: Default
Shipped: true
Operations: open, append, showcaseCommand

The one showcase: working, clickable prototypes of every control.* control and every data node, one page per catalog kind and a page
per chat scenario. Control kinds are real children (child key = the kind); data node kinds are drawn inline from their [Showcase]
examples. The app follows every child's facts and keeps the last 50 in an event log shown on every page: the visible proof each control
signals. Controls are uncontrolled (they keep their own state) except the switch labelled as controlled, whose value the app owns, and
the kanban board, whose cards the app owns: a move the board signals lands in the app's state and the board is drawn again with the card
moved. The query table page shows a table read from a source and one with inline rows the person can select; the form page has a secret
field, which the client stores in the vault and submits only as a reference.
*/
using System.Globalization;
using System.Text.Json;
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
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Gallery;

[Neuron("app.gallery")]
[Screen("app.gallery", Title = "UI Gallery", Icon = "layout-grid", Category = "Developer")]
public sealed partial class GalleryApp : AggregateScreen<GalleryState>
{
    public const string AppName = "gallery";

    private readonly ILogger _logger;
    private string _brain = "preview";

    public GalleryApp() : this(logger: null) { }

    [ActivatorUtilitiesConstructor]
    public GalleryApp(ILogger<GalleryApp>? logger = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<GalleryApp>.Instance;
    }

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

    protected override string Title => "UI Gallery";

    /// <summary>The view of the current state, as the screen draws it.</summary>
    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        _brain = Id.Brain.Value;
        await base.OnActivate(cancellationToken);
        await SyncDensityFromSettingsAsync(cancellationToken);
        await FollowChild<IListBoxControl, SelectionChanged>(GalleryPages.Nav);
        await FollowChild<IButtonControl, Clicked>("control.button");
        await FollowChild<ICheckBoxControl, Toggled>("checkBox");
        await FollowChild<IToggleSwitchControl, Toggled>("toggleSwitch");
        await FollowChild<IToggleSwitchControl, Toggled>(GalleryPages.ControlledSwitch);
        await FollowChild<IExpanderControl, Expanded>("expander");
        await FollowChild<ITabStripControl, SelectionChanged>("tabStrip");
        await FollowChild<IComboBoxControl, SelectionChanged>("comboBox");
        await FollowChild<IComboBoxControl, SelectionChanged>(GalleryPages.ModelPicker);
        await FollowChild<IListBoxControl, SelectionChanged>("listBox");
        await FollowChild<IFormControl, Submitted>("form");
        await FollowChild<ILiveChartControl, ChartChanged>("liveChart");
        await FollowChild<ILiveChartControl, ChartChanged>(GalleryPages.LiveChart);
        await FollowChild<IQueryTableControl, TableChanged>("queryTable");
        await FollowChild<IQueryTableControl, TableChanged>(GalleryPages.TableQuery);
        await FollowChild<IQueryTableControl, TableChanged>(GalleryPages.InlineTable);
        await FollowChild<IQueryTableControl, RowSelected>(GalleryPages.InlineTable);
        await FollowChild<IKanbanControl, SelectionChanged>("kanban");
        await FollowChild<IKanbanControl, CardMoved>("kanban");
        await FollowChild<IStepperControl, SelectionChanged>("stepper");
        await FollowChild<ITreeControl, SelectionChanged>("tree");
        await FollowChild<ITreeControl, NodeExpanded>("tree");
        await FollowChild<ISliderControl, ValueChanged>("slider");
        await FollowChild<IMarkdrawCanvas, CanvasElementAdded>("canvas");
        await FollowChild<IMarkdrawCanvas, CanvasEdgeConnected>("canvas");
        await FollowChild<IMarkdrawCanvas, CanvasElementUpdated>("canvas");
        await FollowChild<IMarkdrawCanvas, CanvasSceneImported>("canvas");
        await FollowChild<IMarkdrawCanvas, CanvasCleared>("canvas");
        await FollowChild<IMarkdrawCanvas, SelectionChanged>("canvas");
        await FollowChild<IDiffControl, DiffUpdated>("codeDiff");
        await FollowChild<IDiffControl, DiffCommentAdded>("codeDiff");
        await FollowChild<ISearchBoxControl, Searched>("searchBox");
        foreach (var thread in ThreadSlots)
        {
            await FollowChild<IChatThreadControl, MessageAppended>(thread);
            await FollowChild<IChatThreadControl, MessageUpdated>(thread);
            await FollowChild<IChatThreadControl, RetryRequested>(thread);
            await FollowChild<IChatThreadControl, Submitted>(thread);
            await FollowChild<IChatThreadControl, StopRequested>(thread);
        }
    }

    private static readonly string[] ThreadSlots =
        ["chatThread", GalleryPages.Message, GalleryPages.FailedReply, GalleryPages.CardInChat, GalleryPages.ActivityRow, GalleryPages.Composer, GalleryPages.Empty, GalleryPages.Waiting];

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
        if (chart is null) { return; }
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

    private static string NormalizeDensity(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "compact" => "compact",
        "spacious" => "spacious",
        _ => "comfortable",
    };

    private async Task SyncDensityFromSettingsAsync(CancellationToken cancellationToken)
    {
        var settingsId = new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey);
        if (!Implements<IUserSettings>(settingsId))
        {
            return;
        }

        try
        {
            var stored = await Get<IUserSettings>(settingsId).Read();
            var density = NormalizeDensity(AppearanceSettingsMapping.From(stored).Density);
            if (!string.Equals(State.Density, density, StringComparison.Ordinal))
            {
                await Show(State with { Density = density });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = cancellationToken;
            Warn_reading_stored_OS_density_for_Galler(_logger, ex);
        }
    }

    private async Task ApplyBrainDensityAsync(string density)
    {
        var appearanceId = new NeuronId(Id.Brain, "os.appearance", IAppearanceSettings.DefaultKey);
        if (Implements<IAppearanceSettings>(appearanceId))
        {
            try
            {
                var resolver = Get<IAppearanceSettings>(appearanceId);
                var current = await resolver.Read();
                await resolver.Apply(current with { Density = density });
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_applying_OS_density_via_IAppearanceS(_logger, ex);
            }
        }

        var settingsId = new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey);
        if (Implements<IUserSettings>(settingsId))
        {
            try
            {
                await Get<IUserSettings>(settingsId).SetVariable(AppearanceSettingsKeys.Density, density);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_writing_OS_density_variable_to_os_se(_logger, ex);
            }
        }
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

    private GalleryState Log<TSignal>(TSignal signal) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        return State.Logged(new GalleryEvent(SignalChild ?? "(outside)", AliasOf(typeof(TSignal)),
            RuntimeProtocol.SerializeToElement(signal, typeof(TSignal)).GetRawText(), Context.Time.GetUtcNow()));
    }

    // Shows a page; a scenario page then writes its sample messages into its chat thread (idempotent by id, so every show is safe).
    private async Task ShowPage(string page, GalleryState basis)
    {
        await Show(basis with { Page = page });
        if (GalleryPages.Seed(page) is { Count: > 0 } seed) { await SendTo(page, new ImportMessages(seed)); }
        // A chart starts with a few points: the chart ignores an event id it holds, so a later show (or one after Append) adds nothing.
        if (page is "liveChart" or GalleryPages.LiveChart)
        {
            foreach (var point in GalleryPages.ChartSeed) { await SendTo(page, new Append(point)); }
        }
    }

    private static string AliasOf(Type signal) => System.Reflection.CustomAttributeExtensions.GetCustomAttribute<SignalAttribute>(signal)!.Alias;

    private Task SendTo<TCommand>(string slot, TCommand command) where TCommand : Signal
        => Send(new Command(slot, AliasOf(typeof(TCommand)), RuntimeProtocol.SerializeToElement(command, typeof(TCommand))));


    [LoggerMessage(Level = LogLevel.Warning, Message = "reading stored OS density for Gallery preview")]
    private static partial void Warn_reading_stored_OS_density_for_Galler(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "applying OS density via IAppearanceSettings")]
    private static partial void Warn_applying_OS_density_via_IAppearanceS(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "writing OS density variable to os.settings")]
    private static partial void Warn_writing_OS_density_variable_to_os_se(ILogger logger, Exception exception);
}
