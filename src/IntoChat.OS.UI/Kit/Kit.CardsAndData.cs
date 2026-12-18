using DigitalBrain.UI;
using IntoChat.OS.UI.Dispatch;

namespace IntoChat.OS.UI;

public static partial class Kit
{
    // ── Rich Cards & Conversation ────────────────────────────────────────────

    /// <summary>Pre-filled inline approval card (<see cref="ApprovalCardNode"/>).</summary>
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

    /// <summary>Disambiguation choice card (<see cref="ChoiceCardNode"/>).</summary>
    public static ChoiceCardNode ChoiceCard(
        string id,
        string question,
        IReadOnlyList<ChoiceOptionNode> options,
        int? pickedIndex = null)
        => new(id, question, options, pickedIndex);

    /// <summary>Conversation timeline and composer (<see cref="DigitalBrain.UI.Conversation"/>).</summary>
    public static DigitalBrain.UI.Conversation Conversation(
        string key,
        IReadOnlyList<MessageNode> messages,
        ComposerNode composer,
        Node? waiting = null,
        string status = "ready",
        ErrorLineNode? error = null,
        DigitalBrain.UI.Button? stop = null,
        EmptyStateNode? empty = null,
        string automationName = "")
        => new(key, messages, composer, waiting, status, error, stop, empty, automationName);

    /// <summary>Structured code diff preview card (<see cref="DiffCardNode"/>).</summary>
    public static DiffCardNode DiffCard(
        string id,
        string repo,
        string targetBranch,
        string headSha,
        int filesChanged,
        int additions,
        int deletions,
        IReadOnlyList<DiffFileNode> files)
        => Ui.DiffCard(id, repo, targetBranch, headSha, filesChanged, additions, deletions, files);

    /// <summary>Pre-filled outbound message draft card (<see cref="DraftCardNode"/>).</summary>
    public static DraftCardNode DraftCard(
        string id,
        string channel,
        string to,
        string body,
        string from,
        string? subject = null,
        string status = "pending",
        DigitalBrain.UI.Button? send = null,
        DigitalBrain.UI.Button? discard = null)
        => new(id, channel, to, body, from, subject, status, send, discard);

    /// <summary>Inline recoverable error line (<see cref="ErrorLineNode"/>).</summary>
    public static ErrorLineNode ErrorLine(
        string what,
        string? detail = null,
        DigitalBrain.UI.Button? action = null)
        => new(what, detail, action);

    /// <summary>Multi-step background job progress card (<see cref="JobCardNode"/>).</summary>
    public static JobCardNode JobCard(
        string title,
        IReadOnlyList<JobStepNode> steps,
        double progress = 0,
        string status = "running",
        string? resultText = null,
        DigitalBrain.UI.Button? cancel = null)
        => new(title, steps, progress, status, resultText, cancel);

    /// <summary>Micro-app telemetry tile (<see cref="MetricTileNode"/>).</summary>
    [DesignComponent(
        "Display/MetricTile",
        flutterSymbol: "UiMetricTile",
        csharpSnippet: """MetricTile("mt-1", "usage", "Turn Latency", "184 ms", delta: "-12%", deltaTone: "done", statusLabel: "Healthy", statusTone: "done")""",
        flutterTemplate: """UiMetricTile(title: "{Title}", value: "{Value}", delta: "{Delta}", statusLabel: "{StatusLabel}")""",
        CatalogKind = "metricTile")]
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
        IReadOnlyList<DigitalBrain.UI.Button>? actions = null)
        => Ui.MetricTile(id, appId, title, value, delta, deltaTone, statusLabel, statusTone, sparkline, threshold, actions);

    /// <summary>Structured record summary card (<see cref="RecordCardNode"/>).</summary>
    public static RecordCardNode RecordCard(
        string objectLabel,
        string name,
        IReadOnlyList<RecordFieldNode> fields,
        string? subtitle = null,
        string linkLabel = "Open Neuron",
        DigitalBrain.UI.Button? open = null)
        => new(objectLabel, name, fields, subtitle, linkLabel, open);

    /// <summary>Secure credential request card (<see cref="SecretCardNode"/>).</summary>
    public static SecretCardNode SecretCard(
        string name,
        string why,
        string savedIn = "Variables and secrets",
        string status = "pending",
        DigitalBrain.UI.Button? enter = null,
        DigitalBrain.UI.Button? skip = null)
        => new(name, why, savedIn, status, enter, skip);

    // ── Composition (Embed) ──────────────────────────────────────────────────

    /// <summary>
    /// Mounts another live neuron's view or surface inside this tree (<see cref="NeuronRef"/>),
    /// enabling recursive micro-frontend composition across compiled and runtime units.
    /// </summary>
    public static NeuronRef Embed(string neuronUri, string refKind = "view")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(refKind);
        return new NeuronRef(refKind, neuronUri);
    }

    // ── Data & Topology ──────────────────────────────────────────────────────

    /// <summary>Sortable tabular data card (<see cref="DataTable"/>).</summary>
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

    /// <summary>Single-series or comparison line chart (<see cref="Chart"/> with <c>chartKind: "line"</c>).</summary>
    public static Chart LineChart(
        string title,
        IReadOnlyList<(string Label, double Value)> points,
        string seriesName = "",
        string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(points);
        return new Chart("line", title, [.. points.Select(p => new ChartPointNode(p.Label, p.Value))], SeriesName: seriesName, Prefix: prefix);
    }

    /// <summary>Column / bar chart (<see cref="Chart"/> with <c>chartKind: "columns"</c>).</summary>
    public static Chart BarChart(
        string title,
        IReadOnlyList<(string Label, double Value)> points,
        string seriesName = "",
        string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(points);
        return new Chart("columns", title, [.. points.Select(p => new ChartPointNode(p.Label, p.Value))], SeriesName: seriesName, Prefix: prefix);
    }

    /// <summary>
    /// Renders an unfolded <see cref="StateGraph{TState}"/> produced by <see cref="AggregateExplorer{TState}"/>
    /// as an interactive <see cref="BrainSceneNode"/> graph view.
    /// </summary>
    public static BrainSceneNode StateGraphView<TState>(
        StateGraph<TState> graph,
        string? selectedStateId = null,
        bool includeRejectedSelfLoops = true) where TState : class
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.ToScene(selectedStateId, includeRejectedSelfLoops);
    }

    /// <summary>Normalizes any pending <see cref="Emit.Owner"/> placeholders inside <paramref name="node"/> to <paramref name="owner"/>.</summary>
    public static Node BindOwner(Node node, string owner)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        return NodeOwnerNormalizer.Normalize(node, owner);
    }
}
