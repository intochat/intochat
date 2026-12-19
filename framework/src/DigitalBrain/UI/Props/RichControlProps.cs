using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

public sealed record ModelChoice(
    string Id,
    string Label,
    string Section,
    string? Icon = null,
    IReadOnlyList<string>? Abilities = null,
    bool Available = true,
    string? Note = null,
    double? Progress = null)
{
    public bool Equals(ModelChoice? other) => other is not null
        && Id == other.Id
        && Label == other.Label
        && Section == other.Section
        && Icon == other.Icon
        && Available == other.Available
        && Note == other.Note
        && Progress == other.Progress
        && SequenceHash.Equal(Abilities, other.Abilities);

    public override int GetHashCode() => HashCode.Combine(
        Id, Label, Section, Icon, Available, Note, Progress,
        Abilities is null ? 0 : SequenceHash.Of(Abilities));
}

public sealed record ChatThreadProps(string Placeholder = "Message", bool CanSend = true, string? ActiveModelLabel = null, string? ActiveProviderIcon = null,
    bool Dictation = false, string Status = "ready", bool Working = false, string? EmptyText = null, ChatThreadError? Error = null,
    bool IsEnabled = true, string? AutomationName = null, IReadOnlyList<ModelChoice>? Models = null, string? ActiveModelId = null,
    string? Conversation = null, bool ReadAloud = false, string? TalkConversation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveContextLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Node? Waiting = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Presence = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AvatarKind = null)
    : ControlProps(IsEnabled, AutomationName)
{
    public const string NoAnswer = "The model did not answer.";
    public const int MaxDrawnMessages = 100;
    public const int MaxDrawnChars = 1_000_000;
    public const string ComposerKey = "composer";
    public const string SelectModelKey = "composer-model";
    public const string PinModelKey = "composer-model-default";
    public const string StopKey = "stop";
    public const string ErrorRetryKey = "error-action";

    public static string RetryKeyOf(string id) => $"retry:{id}";
    public static string RegenerateKeyOf(string id) => $"regenerate:{id}";

    public bool Equals(ChatThreadProps? other) => other is not null
        && IsEnabled == other.IsEnabled
        && AutomationName == other.AutomationName
        && Placeholder == other.Placeholder
        && CanSend == other.CanSend
        && ActiveModelLabel == other.ActiveModelLabel
        && ActiveProviderIcon == other.ActiveProviderIcon
        && Dictation == other.Dictation
        && Status == other.Status
        && Working == other.Working
        && EmptyText == other.EmptyText
        && Equals(Error, other.Error)
        && ActiveModelId == other.ActiveModelId
        && Conversation == other.Conversation
        && ReadAloud == other.ReadAloud
        && TalkConversation == other.TalkConversation
        && ActiveContextLabel == other.ActiveContextLabel
        && Equals(Waiting, other.Waiting)
        && Title == other.Title
        && Presence == other.Presence
        && AvatarKind == other.AvatarKind
        && SequenceHash.Equal(Models, other.Models);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(IsEnabled);
        hash.Add(AutomationName);
        hash.Add(Placeholder);
        hash.Add(CanSend);
        hash.Add(ActiveModelLabel);
        hash.Add(ActiveProviderIcon);
        hash.Add(Dictation);
        hash.Add(Status);
        hash.Add(Working);
        hash.Add(EmptyText);
        hash.Add(Error);
        hash.Add(ActiveModelId);
        hash.Add(Conversation);
        hash.Add(ReadAloud);
        hash.Add(TalkConversation);
        hash.Add(ActiveContextLabel);
        hash.Add(Waiting);
        if (Models is not null) { hash.Add(SequenceHash.Of(Models)); }
        return hash.ToHashCode();
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<CanvasShape>))]
public enum CanvasShape
{
    Rect,
    Diamond,
    Ellipse,
    Frame,
    Text,
    Note,
    Freedraw,
}

public sealed record CanvasElement(
    string Id,
    CanvasShape Shape,
    string Label,
    double X,
    double Y,
    double Width = 160,
    double Height = 64,
    string? Color = null);

public sealed record CanvasEdge(
    string Id,
    string FromNodeId,
    string ToNodeId,
    string? Label = null,
    bool Directed = true);

public static class CanvasRefusals
{
    public const string RevisionConflict = "control.revisionConflict";
    public const string UnknownNode = "control.unknownNode";
    public const string InvalidMermaid = "control.invalidMermaid";
}

public sealed record CanvasProps(
    string Title = "Canvas",
    string Document = "/work/architecture.markdraw",
    bool ShowGrid = true,
    bool IsEnabled = true,
    string? AutomationName = null,
    string? SelectedElementId = null)
    : ControlProps(IsEnabled, AutomationName);
