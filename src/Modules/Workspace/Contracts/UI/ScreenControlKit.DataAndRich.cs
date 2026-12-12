using DigitalBrain;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

public readonly partial struct ScreenControlKit
{
    /// <summary>Mounts an <see cref="ILiveChartControl"/> streaming/reactive telemetry chart neuron.</summary>
    public NeuronRef LiveChart(
        string key,
        string title,
        string kind = "bar",
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(ILiveChartControl), key, new LiveChartProps(title, kind, enabled, automationName));

    /// <summary>Mounts an <see cref="IQueryTableControl"/> sortable, filterable, paginated table neuron.</summary>
    public NeuronRef QueryTable(
        string key,
        string title,
        IReadOnlyList<QueryTableColumn> columns,
        IReadOnlyList<QueryTableRow>? rows = null,
        string? sourceAddress = null,
        string? selectedRowId = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IQueryTableControl), key, new QueryTableProps(title, columns, sourceAddress, enabled, automationName, rows, selectedRowId));

    /// <summary>Mounts an <see cref="IChatThreadControl"/> conversation thread + composer neuron.</summary>
    public NeuronRef ChatThread(
        string key,
        string placeholder = "Message",
        bool canSend = true,
        string? title = null,
        string? presence = null,
        string? avatarKind = null,
        string? activeModelLabel = null,
        string? activeProviderIcon = null,
        IReadOnlyList<ModelChoice>? models = null,
        string? activeModelId = null,
        string status = "ready",
        bool working = false,
        string? emptyText = null,
        ChatThreadError? error = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IChatThreadControl), key, new ChatThreadProps(
            Placeholder: placeholder,
            CanSend: canSend,
            ActiveModelLabel: activeModelLabel,
            ActiveProviderIcon: activeProviderIcon,
            Status: status,
            Working: working,
            EmptyText: emptyText,
            Error: error,
            IsEnabled: enabled,
            AutomationName: automationName,
            Models: models,
            ActiveModelId: activeModelId,
            Title: title,
            Presence: presence,
            AvatarKind: avatarKind));

    /// <summary>Mounts an <see cref="IKanbanControl"/> WIP-enforced board neuron.</summary>
    public NeuronRef Kanban(
        string key,
        string title,
        IReadOnlyList<KanbanColumnItem> columns,
        IReadOnlyList<KanbanCardItem> cards,
        string? selectedCardId = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IKanbanControl), key, new KanbanProps(title, columns, cards, enabled, automationName, selectedCardId));

    /// <summary>Mounts an <see cref="IStepperControl"/> workflow progress stepper neuron.</summary>
    public NeuronRef Stepper(
        string key,
        IReadOnlyList<StepperItem> steps,
        string? title = null,
        string? activeStepId = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IStepperControl), key, new StepperProps(steps, title, enabled, automationName, activeStepId));

    /// <summary>Mounts an <see cref="ITreeControl"/> hierarchical folder/node tree neuron.</summary>
    public NeuronRef Tree(
        string key,
        IReadOnlyList<TreeItem> nodes,
        string? selectedId = null,
        IReadOnlyList<string>? expandedIds = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(ITreeControl), key, new TreeProps(nodes, enabled, automationName, selectedId, expandedIds));

    /// <summary>Mounts an <see cref="ISliderControl"/> numeric range slider neuron.</summary>
    public NeuronRef Slider(
        string key,
        string label,
        double min = 0,
        double max = 100,
        double step = 1,
        string unit = "",
        double? value = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(ISliderControl), key, new SliderProps(label, min, max, step, unit, enabled, automationName, value));

    /// <summary>Mounts an <see cref="IMarkdrawCanvas"/> interactive architecture/diagram canvas neuron.</summary>
    public NeuronRef Canvas(
        string key,
        string title = "Canvas",
        string document = "/work/architecture.markdraw",
        bool showGrid = true,
        string? selectedElementId = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IMarkdrawCanvas), key, new CanvasProps(title, document, showGrid, enabled, automationName, selectedElementId));

    /// <summary>Mounts an <see cref="IDiffControl"/> code review &amp; inline comment diff neuron.</summary>
    public NeuronRef CodeDiff(
        string key,
        string title = "Code Diff",
        bool splitMode = false,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IDiffControl), key, new CodeDiffProps(title, splitMode, enabled, automationName));
}
