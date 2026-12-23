using IntoChat.UI.Dispatch;

namespace IntoChat.UI;

public static partial class Kit
{
    public static ApprovalCardNode ApprovalCard(
        string key,
        string id,
        string title,
        string summary,
        IReadOnlyList<ApprovalRowNode> rows,
        string valueLabel = "Value",
        string systemName = "DigitalBrain",
        string status = "pending",
        Resolve? resolve = null,
        string? sourceNeuronUri = null,
        string? icon = null,
        string? capabilityLabel = null,
        string automationName = "")
        => new(key, id, title, summary, rows, valueLabel, systemName, status, resolve, sourceNeuronUri, icon, capabilityLabel, automationName);

    public static Conversation Conversation(
        string key,
        IReadOnlyList<MessageNode> messages,
        ComposerNode composer,
        Node? waiting = null,
        string status = "ready",
        ErrorLineNode? error = null,
        IntoChat.UI.Button? stop = null,
        EmptyStateNode? empty = null,
        string automationName = "")
        => new(key, messages, composer, waiting, status, error, stop, empty, automationName);

    public static ErrorLineNode ErrorLine(
        string what,
        string? detail = null,
        IntoChat.UI.Button? action = null)
        => new(what, detail, action);

    public static MetricTileNode MetricTile(
        string id,
        string appId,
        string title,
        string value,
        string? delta = null,
        string deltaTone = "neutral",
        string? statusLabel = null,
        string statusTone = "neutral",
        IReadOnlyList<double>? sparkline = null,
        double? threshold = null,
        IReadOnlyList<IntoChat.UI.Button>? actions = null)
        => new MetricTileNode(id, appId, title, value, delta, deltaTone, statusLabel, statusTone, sparkline, threshold, actions);

    public static NeuronRef Embed(string neuronUri, string refKind = "view")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(refKind);
        return new NeuronRef(refKind, neuronUri);
    }

    public static DataTable Table(
        string title,
        IReadOnlyList<string> columns,
        IReadOnlyList<IReadOnlyList<string>> rows,
        string? sourceNeuronUri = null)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        return new DataTable(title, columns, rows, sourceNeuronUri);
    }

    public static Chart LineChart(
        string title,
        IReadOnlyList<(string Label, double Value)> points,
        string seriesName = "",
        string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(points);
        return new Chart("line", title, [.. points.Select(static p => new ChartPointNode(p.Label, p.Value))], SeriesName: seriesName, Prefix: prefix);
    }

    public static Chart BarChart(
        string title,
        IReadOnlyList<(string Label, double Value)> points,
        string seriesName = "",
        string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(points);
        return new Chart("columns", title, [.. points.Select(static p => new ChartPointNode(p.Label, p.Value))], SeriesName: seriesName, Prefix: prefix);
    }

    public static BrainSceneNode StateGraphView(
        StateGraph graph,
        string? selectedStateId = null,
        bool includeRejectedSelfLoops = true)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ToScene(selectedStateId, includeRejectedSelfLoops);
    }

    public static Node BindOwner(Node node, string owner)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        return NodeOwnerNormalizer.Normalize(node, owner);
    }
}
