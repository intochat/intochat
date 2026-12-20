using System.ComponentModel;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

public sealed record ApprovalRowNode(string Label, string OldValue, string NewValue, string? Amount = null, bool Warn = false);

[ViewNode("approvalCard")]
public sealed record ApprovalCardNode(
    string Key,
    string Id,
    string Title,
    string Summary,
    IReadOnlyList<ApprovalRowNode> Rows,
    string ValueLabel = "Value",
    string SystemName = "DigitalBrain",
    string Status = "pending",
    Resolve? Resolve = null,
    string? SourceNeuronUri = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Icon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CapabilityLabel = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName) ? AutomationName : !string.IsNullOrWhiteSpace(Title) ? Title : Key ?? "";

    public bool Equals(ApprovalCardNode? other) =>
        other is not null &&
        Id == other.Id &&
        Title == other.Title &&
        Summary == other.Summary &&
        ValueLabel == other.ValueLabel &&
        SystemName == other.SystemName &&
        Status == other.Status &&
        SourceNeuronUri == other.SourceNeuronUri &&
        Icon == other.Icon &&
        CapabilityLabel == other.CapabilityLabel &&
        Key == other.Key &&
        AutomationName == other.AutomationName &&
        Equals(Resolve, other.Resolve) &&
        Rows.SequenceEqual(other.Rows);

    public override int GetHashCode() => HashCode.Combine(Id, Title, Status, Rows.Count);
}

public sealed record ChoiceOptionNode(string Title, string? Detail = null, Button? Pick = null, string? Icon = null);

[ViewNode("choiceCard")]
public sealed record ChoiceCardNode(
    string Id,
    string Question,
    IReadOnlyList<ChoiceOptionNode> Options,
    int? PickedIndex = null) : Node
{
    public bool Equals(ChoiceCardNode? other) =>
        other is not null &&
        Id == other.Id &&
        Question == other.Question &&
        PickedIndex == other.PickedIndex &&
        Options.SequenceEqual(other.Options);

    public override int GetHashCode() => HashCode.Combine(Id, Question, Options.Count);
}

[ViewNode("draftCard")]
public sealed record DraftCardNode(
    string Id,
    string Channel,
    string To,
    string Body,
    string From,
    string? Subject = null,
    string Status = "pending",
    Button? Send = null,
    Button? Discard = null) : Node;

public sealed record RecordFieldNode(string Label, string Value, bool Warn = false);

[ViewNode("recordCard")]
public sealed record RecordCardNode(
    string ObjectLabel,
    string Name,
    IReadOnlyList<RecordFieldNode> Fields,
    string? Subtitle = null,
    string LinkLabel = "Open Neuron",
    Button? Open = null) : Node
{
    public bool Equals(RecordCardNode? other) =>
        other is not null &&
        ObjectLabel == other.ObjectLabel &&
        Name == other.Name &&
        Subtitle == other.Subtitle &&
        LinkLabel == other.LinkLabel &&
        Equals(Open, other.Open) &&
        Fields.SequenceEqual(other.Fields);

    public override int GetHashCode() => HashCode.Combine(ObjectLabel, Name, Fields.Count);
}

[ViewNode("secretCard")]
public sealed record SecretCardNode(
    string Name,
    string Why,
    string SavedIn = "Variables and secrets",
    string Status = "pending",
    Button? Enter = null,
    Button? Skip = null) : Node;

public sealed record JobStepNode(string Label, string Status = "waiting", string? Detail = null);

[ViewNode("jobCard")]
public sealed record JobCardNode(
    string Title,
    IReadOnlyList<JobStepNode> Steps,
    double Progress = 0,
    string Status = "running",
    string? ResultText = null,
    Button? Cancel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Button? OpenArtifact = null) : Node
{
    public bool Equals(JobCardNode? other) =>
        other is not null &&
        Title == other.Title &&
        Progress.Equals(other.Progress) &&
        Status == other.Status &&
        ResultText == other.ResultText &&
        Equals(Cancel, other.Cancel) &&
        Equals(OpenArtifact, other.OpenArtifact) &&
        Steps.SequenceEqual(other.Steps);

    public override int GetHashCode() => HashCode.Combine(Title, Status, Steps.Count);
}

[ViewNode("diffCard")]
public sealed record DiffCardNode(
    string Id,
    string Repo,
    string TargetBranch,
    string HeadSha,
    int FilesChanged,
    int Additions,
    int Deletions,
    IReadOnlyList<DiffFileNode> Files) : Node
{
    public bool Equals(DiffCardNode? other) =>
        other is not null
        && Id == other.Id
        && Repo == other.Repo
        && TargetBranch == other.TargetBranch
        && HeadSha == other.HeadSha
        && FilesChanged == other.FilesChanged
        && Additions == other.Additions
        && Deletions == other.Deletions
        && Files.SequenceEqual(other.Files);

    public override int GetHashCode() => HashCode.Combine(Id, Repo, TargetBranch, HeadSha, Files.Count);
}

public sealed record DiffFileNode(
    string Path,
    string ChangeKind,
    int Additions,
    int Deletions,
    IReadOnlyList<DiffHunkNode> Hunks)
{
    public bool Equals(DiffFileNode? other) =>
        other is not null
        && Path == other.Path
        && ChangeKind == other.ChangeKind
        && Additions == other.Additions
        && Deletions == other.Deletions
        && Hunks.SequenceEqual(other.Hunks);

    public override int GetHashCode() => HashCode.Combine(Path, ChangeKind, Additions, Deletions, Hunks.Count);
}

public sealed record DiffHunkNode(
    string Header,
    IReadOnlyList<string> Lines)
{
    public bool Equals(DiffHunkNode? other) =>
        other is not null
        && Header == other.Header
        && Lines.SequenceEqual(other.Lines);

    public override int GetHashCode() => HashCode.Combine(Header, Lines.Count);
}
