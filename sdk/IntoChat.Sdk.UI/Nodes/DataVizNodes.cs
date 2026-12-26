using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record DataTable(
    string Title,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    string? SourceNeuronUri = null,
    string From = "DigitalBrain") : Node
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Select { get; init; }

    public bool Equals(DataTable? other) =>
        other is not null &&
        Title == other.Title &&
        Equals(Select, other.Select) &&
        SourceNeuronUri == other.SourceNeuronUri &&
        From == other.From &&
        Columns.SequenceEqual(other.Columns) &&
        Rows.Count == other.Rows.Count &&
        Rows.Zip(other.Rows).All(pair => pair.First.SequenceEqual(pair.Second));

    public override int GetHashCode() => HashCode.Combine(Title, Columns.Count, Rows.Count);
}

public sealed record ChartPointNode(string Label, double Value);

public sealed record Chart(
    [property: JsonPropertyName("chartKind")] string Kind,
    string Title,
    IReadOnlyList<ChartPointNode> Points,
    IReadOnlyList<double>? ComparePoints = null,
    string SeriesName = "",
    string CompareName = "",
    string? SourceNeuronUri = null,
    string From = "DigitalBrain",
    string Prefix = "") : Node
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Select { get; init; }

    public bool Equals(Chart? other) =>
        other is not null &&
        Kind == other.Kind &&
        Equals(Select, other.Select) &&
        Title == other.Title &&
        SeriesName == other.SeriesName &&
        CompareName == other.CompareName &&
        SourceNeuronUri == other.SourceNeuronUri &&
        From == other.From &&
        Prefix == other.Prefix &&
        Points.SequenceEqual(other.Points) &&
        ((ComparePoints is null && other.ComparePoints is null) ||
         (ComparePoints is not null && other.ComparePoints is not null && ComparePoints.SequenceEqual(other.ComparePoints)));

    public override int GetHashCode() => HashCode.Combine(Kind, Title, Points.Count);
}



public sealed record BrainGraphNode(
    string Id,
    string Label,
    string Uri,
    string Kind,
    double X,
    double Y,
    double Z,
    string Status = "idle",
    string? Subtitle = null,
    Button? Select = null);

public sealed record BrainGraphSynapse(
    string FromId,
    string ToId,
    string? SignalLabel = null,
    bool Active = false);

public sealed record BrainSceneNode(
    IReadOnlyList<BrainGraphNode> Nodes,
    IReadOnlyList<BrainGraphSynapse> Synapses,
    string? SelectedId = null) : Node
{
    public bool PauseRotation { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ZoomTargetId { get; init; }

    public double TargetZoom { get; init; } = 1.0;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Command? Select { get; init; }

    public bool Equals(BrainSceneNode? other) =>
        other is not null &&
        SelectedId == other.SelectedId &&
        Equals(Select, other.Select) &&
        PauseRotation == other.PauseRotation &&
        ZoomTargetId == other.ZoomTargetId &&
        TargetZoom.Equals(other.TargetZoom) &&
        Nodes.SequenceEqual(other.Nodes) &&
        Synapses.SequenceEqual(other.Synapses);

    public override int GetHashCode() => HashCode.Combine(SelectedId, PauseRotation, ZoomTargetId, Nodes.Count, Synapses.Count);
}

public sealed record WebBrowser(
    string Key,
    string Url,
    string? Title = null,
    double Height = 520,
    string ExecutionMode = "wasm-ui",
    string AutomationName = "",
    string Chrome = "full",
    bool EmbedBlocked = false) : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName) ? AutomationName : !string.IsNullOrWhiteSpace(Title) ? Title! : Key ?? "";
}

public sealed record NeuronRef([property: JsonPropertyName("refKind")] string Kind, string NeuronUri,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] System.Text.Json.JsonElement? Props = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NeuronType = null) : Node
{
    public const string ChildKind = "child";
}
