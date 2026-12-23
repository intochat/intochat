using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.Capabilities.Identity;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;
using IntoChat.UI;

namespace IntoChat.Chat;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$by")]
[JsonDerivedType(typeof(Participant.Human), "person")]
[JsonDerivedType(typeof(Participant.Assistant), "agent")]
public abstract record Participant
{
    public sealed record Human(AccountId Account) : Participant;
    public sealed record Assistant(string AgentId) : Participant;
}

public sealed record MessageReaction(string Emoji, string[] Accounts);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$entry")]
[JsonDerivedType(typeof(Said), "said")]
[JsonDerivedType(typeof(Called), "called")]
[JsonDerivedType(typeof(Returned), "returned")]
[JsonDerivedType(typeof(Summarized), "summarized")]
public abstract record ConversationEntry(EntryId Id, Participant By, DateTimeOffset At, Visibility Visible);

[GenerateSerializer, Alias("conversation.attachment-ref")]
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

public sealed record Said(
    EntryId Id,
    Participant By,
    DateTimeOffset At,
    string Text,
    ModelId? Model = null,
    EntryId? Replaces = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SenderIdentity? Sender = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AttachmentRef[]? Attachments = null,
    Visibility Visible = Visibility.Everyone,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MessageId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EntryId? ReplyTo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MessageReaction[]? Reactions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? EditedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Deleted = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CallSummaryDto? CallSummary = null) : ConversationEntry(Id, By, At, Visible)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GiTurnReceipt? GiReceipt { get; init; }
}

public sealed record Called(
    EntryId Id,
    Participant By,
    DateTimeOffset At,
    string Tool,
    string ArgsJson) : ConversationEntry(Id, By, At, Visibility.Agents);

public sealed record Returned(
    EntryId Id,
    Participant By,
    DateTimeOffset At,
    string Tool,
    string ResultJson,
    bool Ok,
    CardEntry? Card,
    Visibility Visible = Visibility.Owner) : ConversationEntry(Id, By, At, Visible);

public sealed record Summarized(
    EntryId Id,
    Participant By,
    DateTimeOffset At,
    string Summary,
    EntryId UpTo) : ConversationEntry(Id, By, At, Visibility.Agents);

public sealed record CardEntry(string Kind, string Title, string? NodeJson);

[GenerateSerializer, Alias("conversation.ui-card-payload")]
public sealed record UiCardPayload(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Title,
    [property: Id(2)] string? NodeJson = null,
    [property: Id(3)] string? ScreenType = null,
    [property: Id(4)] string? ScreenKey = null);

public sealed record SeatedAgentSummary(
    string AgentId,
    string DisplayName,
    string? Handle = null,
    string? MemoryScopeKey = null,
    bool IsLead = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModelId? Model = null);

[GenerateSerializer, Alias("conversation.reply-handle")]
public sealed record ReplyHandle(
    [property: Id(0)] string ReplyId,
    [property: Id(1)] EntryId EntryId,
    [property: Id(2)] string AgentHandle,
    [property: Id(3)] long Revision);

[GenerateSerializer, Alias("conversation.turn-slice")]
public sealed record TurnSlice(
    [property: Id(0)] ReplyHandle Reply,
    [property: Id(1)] long PriorRevision,
    [property: Id(2)] ThreadTrustPosture TrustPosture,
    [property: Id(3)] string? Title,
    [property: Id(4)] AgentDefinition? SeatedAgent,
    [property: Id(5)] Said? CurrentSaid,
    [property: Id(6)] string? LatestSummary,
    [property: Id(7)] EntryId? SummaryUpTo,
    [property: Id(8)] ConversationEntry[] PostSummaryEntries,
    [property: Id(9)] bool AlreadyAnswered = false);

public sealed record ConversationView(
    ConversationId Id,
    long Revision,
    Participant[] Participants,
    ConversationEntry[] Entries,
    AgentRun? Active,
    AgentRun[] Runs,
    bool Blocked,
    string[] Contexts)
{
    public EntryId? Replacing { get; init; }
    public string? BlockedReason { get; init; }
    public ThreadTrustPosture TrustPosture { get; init; } = ThreadTrustPosture.OwnerTrusted;
    public ThreadKind Kind { get; init; } = ThreadKind.DirectAssistant;
    public string? Title { get; init; }
    public string? LeadAgentId { get; init; }
    public PinnedScreen[] PinnedScreens { get; init; } = [];
    public string[] PresentAccounts { get; init; } = [];
    public SeatedAgentSummary[] SeatedAgents { get; init; } = [];
    public string? HandoffLimitNotice { get; init; }
    public bool Archived { get; init; }
}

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
