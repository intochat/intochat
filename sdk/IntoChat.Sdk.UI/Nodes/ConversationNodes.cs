using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.UI.Nodes;

public sealed record Conversation(
    string Key,
    IReadOnlyList<MessageNode> Messages,
    ComposerNode Composer,
    Node? Waiting = null,
    string Status = "ready",
    ErrorLineNode? Error = null,
    Button? Stop = null,
    EmptyStateNode? Empty = null,
    string AutomationName = "") : Node
{
    public string AutomationName { get; init; } = !string.IsNullOrWhiteSpace(AutomationName) ? AutomationName : Key ?? "";

    public bool Equals(Conversation? other) =>
        other is not null
        && Key == other.Key
        && AutomationName == other.AutomationName
        && Messages.SequenceEqual(other.Messages)
        && Equals(Composer, other.Composer)
        && Equals(Waiting, other.Waiting)
        && Status == other.Status
        && Equals(Error, other.Error)
        && Equals(Stop, other.Stop)
        && Equals(Empty, other.Empty);

    public override int GetHashCode() => HashCode.Combine(Key, Messages.Count, Status);
}

public sealed record MessageNode(
    string Id,
    string Role,
    string Text,
    IReadOnlyList<Node>? Cards = null,
    IReadOnlyList<ActivityNode>? Activities = null,
    string Status = "completed",
    string? Model = null,
    Button? Retry = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ModelLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProviderIcon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ErrorLineNode? Error = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SenderIdentity? Sender = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<AttachmentNode>? Attachments = null)
{
    public bool Equals(MessageNode? other) =>
        other is not null
        && Id == other.Id
        && Role == other.Role
        && Text == other.Text
        && SequenceEquals(Cards, other.Cards)
        && SequenceEquals(Activities, other.Activities)
        && Status == other.Status
        && Model == other.Model
        && ModelLabel == other.ModelLabel
        && ProviderIcon == other.ProviderIcon
        && Equals(Retry, other.Retry)
        && Equals(Error, other.Error)
        && Equals(Sender, other.Sender)
        && SequenceEquals(Attachments, other.Attachments);

    public override int GetHashCode() => HashCode.Combine(Id, Role, Text, Status);

    private static bool SequenceEquals<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b) =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.SequenceEqual(b));
}

public sealed record AttachmentNode(
    string Id,
    string Kind,
    string FileName,
    string MediaType,
    int SizeBytes,
    string Url,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DurationMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Transcript = null);

public sealed record ActivityNode(
    string Id,
    string Title,
    string Status = "done",
    string? Detail = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Icon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category = null);

public sealed record ComposerNode(
    string Key,
    Command OnSubmit,
    string Placeholder = "Message",
    bool Enabled = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveModelLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveProviderIcon = null,
    bool Dictation = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActiveContextLabel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Command? OnClearContext = null);

public sealed record ModelSelectNode(string Key, Command OnSubmit);

