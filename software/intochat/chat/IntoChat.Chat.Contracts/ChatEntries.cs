using System.Text.Json.Serialization;
using IntoChat.Capabilities.Identity;
using IntoChat.Modules.AI.Models;
using IntoChat.UI;
using Orleans;

namespace IntoChat.Chat.Contracts;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$by")]
[JsonDerivedType(typeof(Participant.Human), "person")]
[JsonDerivedType(typeof(Participant.Assistant), "agent")]
public abstract record Participant
{
    [GenerateSerializer, Alias("chat.contracts.participant.human")]
    public sealed record Human([property: Id(0)] AccountId Account) : Participant;

    [GenerateSerializer, Alias("chat.contracts.participant.assistant")]
    public sealed record Assistant([property: Id(0)] string AgentId) : Participant;
}

[GenerateSerializer, Alias("chat.contracts.message-reaction")]
public sealed record MessageReaction(
    [property: Id(0)] string Emoji,
    [property: Id(1)] string[] Accounts);

[GenerateSerializer]
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$entry")]
[JsonDerivedType(typeof(Said), "said")]
[JsonDerivedType(typeof(Called), "called")]
[JsonDerivedType(typeof(Returned), "returned")]
[JsonDerivedType(typeof(Summarized), "summarized")]
public abstract record ConversationEntry(
    [property: Id(0)] EntryId Id,
    [property: Id(1)] Participant By,
    [property: Id(2)] DateTimeOffset At,
    [property: Id(3)] Visibility Visible);

[GenerateSerializer, Alias("chat.contracts.attachment-ref")]
public sealed record AttachmentRef(
    [property: Id(0)] string Id,
    [property: Id(1)] string Kind,
    [property: Id(2)] string FileName,
    [property: Id(3)] string MediaType,
    [property: Id(4)] long SizeBytes,
    [property: Id(5)] string Url,
    [property: Id(6)] int? DurationMs = null,
    [property: Id(7)] string? Transcript = null,
    [property: Id(8)] string? Sha256 = null,
    [property: Id(9), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BlobId = null,
    [property: Id(10), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BlobSha256 = null,
    [property: Id(11), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SenderBrainId = null);

[GenerateSerializer, Alias("chat.contracts.entry.said")]
public sealed record Said(
    EntryId Id,
    Participant By,
    DateTimeOffset At,
    [property: Id(0)] string Text,
    [property: Id(1)] ModelId? Model = null,
    [property: Id(2)] EntryId? Replaces = null,
    [property: Id(3), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SenderIdentity? Sender = null,
    [property: Id(4), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AttachmentRef[]? Attachments = null,
    Visibility Visible = Visibility.Everyone,
    [property: Id(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MessageId = null,
    [property: Id(6), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EntryId? ReplyTo = null,
    [property: Id(7), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MessageReaction[]? Reactions = null,
    [property: Id(8), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? EditedAt = null,
    [property: Id(9), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Deleted = false,
    [property: Id(10), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CallSummaryDto? CallSummary = null) : ConversationEntry(Id, By, At, Visible);

[GenerateSerializer, Alias("chat.contracts.entry.called")]
public sealed record Called(
    EntryId Id,
    Participant By,
    DateTimeOffset At,
    [property: Id(0)] string Tool,
    [property: Id(1)] string ArgsJson) : ConversationEntry(Id, By, At, Visibility.Agents);

[GenerateSerializer, Alias("chat.contracts.entry.returned")]
public sealed record Returned(
    EntryId Id,
    Participant By,
    DateTimeOffset At,
    [property: Id(0)] string Tool,
    [property: Id(1)] string ResultJson,
    [property: Id(2)] bool Ok,
    [property: Id(3)] CardEntry? Card,
    Visibility Visible = Visibility.Owner) : ConversationEntry(Id, By, At, Visible);

[GenerateSerializer, Alias("chat.contracts.entry.summarized")]
public sealed record Summarized(
    EntryId Id,
    Participant By,
    DateTimeOffset At,
    [property: Id(0)] string Summary,
    [property: Id(1)] EntryId UpTo) : ConversationEntry(Id, By, At, Visibility.Agents);

[GenerateSerializer, Alias("chat.contracts.card-entry")]
public sealed record CardEntry(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Title,
    [property: Id(2)] string? NodeJson);

[GenerateSerializer, Alias("chat.contracts.ui-card-payload")]
public sealed record UiCardPayload(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Title,
    [property: Id(2)] string? NodeJson = null,
    [property: Id(3)] string? ScreenType = null,
    [property: Id(4)] string? ScreenKey = null);

[GenerateSerializer, Alias("chat.contracts.seated-agent-summary")]
public sealed record SeatedAgentSummary(
    [property: Id(0)] string AgentId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string? Handle = null,
    [property: Id(3)] string? MemoryScopeKey = null,
    [property: Id(4)] bool IsLead = false,
    [property: Id(5), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelId? Model = null);

[GenerateSerializer, Alias("chat.contracts.reply-handle")]
public sealed record ReplyHandle(
    [property: Id(0)] string ReplyId,
    [property: Id(1)] EntryId EntryId,
    [property: Id(2)] string AgentHandle,
    [property: Id(3)] long Revision);

public static class EntryIds
{
    private const string PostPrefix = "post/";
    private const string VoicePrefix = "voice/";

    public static EntryId Said(string runId) => new(runId + "/said");
    public static EntryId Reply(string runId) => new(runId + "/reply");
    public static EntryId Call(string runId, string callId) => new($"{runId}/call/{callId}");
    public static EntryId Result(string runId, string callId) => new($"{runId}/result/{callId}");
    public static EntryId Summary(string runId) => new(runId + "/summary");
    public static EntryId Post(string id) => new(PostPrefix + id);
    public static EntryId Heard(string id) => new($"{VoicePrefix}{id}/heard");
    public static EntryId Spoken(string id) => new($"{VoicePrefix}{id}/spoken");

    public static string? RunOf(EntryId id)
    {
        var value = id.Value;
        if (string.IsNullOrEmpty(value)
            || value.StartsWith(PostPrefix, StringComparison.Ordinal)
            || value.StartsWith(VoicePrefix, StringComparison.Ordinal))
        {
            return null;
        }
        var slash = value.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 ? value[..slash] : null;
    }

    public static string? CallOf(EntryId id)
    {
        var value = id.Value;
        if (string.IsNullOrEmpty(value)
            || value.StartsWith(PostPrefix, StringComparison.Ordinal)
            || value.StartsWith(VoicePrefix, StringComparison.Ordinal))
        {
            return null;
        }
        var first = value.IndexOf('/', StringComparison.Ordinal);
        if (first <= 0 || first + 1 >= value.Length) { return null; }
        var rest = value.AsSpan(first + 1);
        if (rest.StartsWith("call/", StringComparison.Ordinal) && rest.Length > 5) { return rest[5..].ToString(); }
        if (rest.StartsWith("result/", StringComparison.Ordinal) && rest.Length > 7) { return rest[7..].ToString(); }
        return null;
    }
}
