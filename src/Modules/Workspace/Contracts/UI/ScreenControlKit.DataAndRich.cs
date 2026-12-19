using DigitalBrain;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

public readonly partial struct ScreenControlKit
{
    public NeuronRef LiveChart(
        string key,
        string title,
        string kind = "bar",
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(ILiveChartControl), key, new LiveChartProps(title, kind, enabled, automationName));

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

    public NeuronRef ChatThread(
        string key, string placeholder = "Message", bool canSend = true, string? title = null,
        string? presence = null, string? avatarKind = null, string? activeModelLabel = null,
        string? activeProviderIcon = null, IReadOnlyList<ModelChoice>? models = null,
        string? activeModelId = null, string status = "ready", bool working = false,
        string? emptyText = null, ChatThreadError? error = null, bool enabled = true, string? automationName = null)
        => _mount(typeof(IChatThreadControl), key, new ChatThreadProps(
            Placeholder: placeholder, CanSend: canSend, ActiveModelLabel: activeModelLabel,
            ActiveProviderIcon: activeProviderIcon, Status: status, Working: working, EmptyText: emptyText,
            Error: error, IsEnabled: enabled, AutomationName: automationName, Models: models,
            ActiveModelId: activeModelId, Title: title, Presence: presence, AvatarKind: avatarKind));

    public NeuronRef Kanban(
        string key,
        string title,
        IReadOnlyList<KanbanColumnItem> columns,
        IReadOnlyList<KanbanCardItem> cards,
        string? selectedCardId = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IKanbanControl), key, new KanbanProps(title, columns, cards, enabled, automationName, selectedCardId));

    public NeuronRef Stepper(
        string key,
        IReadOnlyList<StepperItem> steps,
        string? title = null,
        string? activeStepId = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IStepperControl), key, new StepperProps(steps, title, enabled, automationName, activeStepId));

    public NeuronRef Tree(
        string key,
        IReadOnlyList<TreeItem> nodes,
        string? selectedId = null,
        IReadOnlyList<string>? expandedIds = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(ITreeControl), key, new TreeProps(nodes, enabled, automationName, selectedId, expandedIds));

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

    public NeuronRef Canvas(
        string key,
        string title = "Canvas",
        string document = "/work/architecture.markdraw",
        bool showGrid = true,
        string? selectedElementId = null,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IMarkdrawCanvas), key, new CanvasProps(title, document, showGrid, enabled, automationName, selectedElementId));

    public NeuronRef CodeDiff(
        string key,
        string title = "Code Diff",
        bool splitMode = false,
        bool enabled = true,
        string? automationName = null)
        => _mount(typeof(IDiffControl), key, new CodeDiffProps(title, splitMode, enabled, automationName));
}
