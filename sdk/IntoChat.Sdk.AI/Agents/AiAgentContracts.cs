using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI.Agents
{

    [GenerateSerializer, Immutable, Alias("os.ai.ui-card-payload")]
    public sealed record UiCardPayload(
        [property: Id(0)] string Kind,
        [property: Id(1)] string Title,
        [property: Id(2)] string JsonPayload);

    [GenerateSerializer, Immutable, Alias("os.ai.ask-result")]
    public sealed record AiAskResult(
        [property: Id(0)] string Text,
        [property: Id(1)] string? ModelId = null,
        [property: Id(2)] UiCardPayload[]? Cards = null,
        [property: Id(3)] string? Error = null)
    {
        public bool Succeeded => Error is null;
    }

    public enum AgentTurnEventKind
    {
        ThinkingDelta = 0,
        ToolCallStarted = 1,
        ToolCallCompleted = 2,
        TextDelta = 3,
        ToolApprovalRequested = 4,
        TaskProgressUpdated = 5,
        QuotaUpdated = 6,
    }

    [GenerateSerializer, Immutable, Alias("os.ai.task-progress-step")]
    public sealed record AgentTaskProgressStepDto(
        [property: Id(0)] string Label,
        [property: Id(1)] string Status);

    [GenerateSerializer, Immutable, Alias("os.ai.task-progress")]
    public sealed record AgentTaskProgressDto(
        [property: Id(0)] string Title,
        [property: Id(1)] AgentTaskProgressStepDto[] Steps);

    [GenerateSerializer, Immutable, Alias("os.ai.turn-stream-event")]
    public sealed record AgentTurnStreamEvent(
        [property: Id(0)] string ReplyId,
        [property: Id(1)] AgentTurnEventKind Kind,
        [property: Id(2)] string Text = "",
        [property: Id(3)] string? CallId = null,
        [property: Id(4)] string? ToolName = null,
        [property: Id(5)] string? ArgumentsJson = null,
        [property: Id(6)] bool? Succeeded = null,
        [property: Id(7)] string? ModelId = null,
        [property: Id(8)] AgentTaskProgressDto? Progress = null,
        [property: Id(9)] ComputeQuotaNotice? Quota = null);

    [GenerateSerializer, Immutable, Alias("os.ai.turn-history-msg")]
    public sealed record ChatTurnMessage(
        [property: Id(0)] string Role,
        [property: Id(1)] string AuthorName,
        [property: Id(2)] string Text);

    public interface IAgentTurnDispatcher
    {
        Task DispatchAsync(BrainId brain, AgentTurnRequested turn, ChatTurnMessage[] history, CancellationToken ct = default);

        Task CancelAsync(BrainId brain, AgentTurnCancelled cancel, CancellationToken ct = default);
    }

    [NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
    public interface IAiAsk : INeuron
    {
        public const string TypeName = "os.ai.ask";

        Task<AiAskResult> AskAsync(
            string systemPrompt,
            string userPrompt,
            ModelRole role = ModelRole.Medium,
            ModelId? explicitModel = null,
            string[]? toolSources = null,
            CancellationToken ct = default);

        Task<AiAskResult> StartTurnAsync(
            AgentTurnRequested request,
            ChatTurnMessage[] history,
            CancellationToken ct = default);

        [AlwaysInterleave]
        Task CancelTurnAsync(string runId, CancellationToken ct = default);
    }

    public static class AgentTurnErrorCodes
    {
        public const string NoProviderConfigured = "no_provider_configured";
        public const string ProviderAuthFailed = "provider_auth_failed";
        public const string ProviderBillingLimit = "provider_billing_limit";
        public const string ProviderRateLimited = "provider_rate_limited";
        public const string ProviderUnavailable = "provider_unavailable";
        public const string TurnTimedOut = "turn_timed_out";
        public const string UnknownError = "unknown_error";
    }

    [GenerateSerializer, Immutable, Alias("os.ai.turn-failure")]
    public sealed record AgentTurnFailure(
        [property: Id(0)] string Code,
        [property: Id(1)] string UserMessage,
        [property: Id(2)] string? TechnicalDetail = null);

    [NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
    public interface IAgentTurnSink : INeuron
    {
        public const string TypeName = "os.ai.turn-sink";

        [AlwaysInterleave]
        Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default);

        [AlwaysInterleave]
        Task StreamEventAsync(AgentTurnStreamEvent evt, CancellationToken ct = default);

        [AlwaysInterleave]
        Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default);

        [AlwaysInterleave]
        Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards = null, string? modelId = null, CancellationToken ct = default);

        [AlwaysInterleave]
        Task FailReplyAsync(string replyId, string error, CancellationToken ct = default);

        [AlwaysInterleave]
        Task FailReplyAsync(string replyId, AgentTurnFailure failure, CancellationToken ct = default);
    }

    [GenerateSerializer, Immutable, Alias("os.ai.turn-authority")]
    public sealed record AgentTurnAuthority(
        [property: Id(0)] bool IsOwnerTrusted,
        [property: Id(1)] string MemoryScopeKey,
        [property: Id(2)] string? SharedRoomId = null)
    {
        public bool AllowsOwnerMemory => IsOwnerTrusted;
        public bool AllowsHostFilesystem => IsOwnerTrusted;
        public bool AllowsOwnerSecrets => IsOwnerTrusted;

        public static AgentTurnAuthority OwnerTrusted(string scopeKey = "owner") => new(true, scopeKey);

        public static AgentTurnAuthority SharedRoomOnly(string roomId) => new(false, $"shared-room:{roomId}", roomId);
    }

    [GenerateSerializer, Signal("os.ai.turn.requested")]
    public sealed record AgentTurnRequested(
        [property: Id(0)] string ConversationId,
        [property: Id(1)] string UserEntryId,
        [property: Id(2)] string AgentHandle,
        [property: Id(3)] string Prompt,
        [property: Id(4)] AgentTurnAuthority Authority,
        [property: Id(5)] NeuronId? ReplySink = null,
        [property: Id(6)] ModelRole Role = ModelRole.Medium,
        [property: Id(7)] ModelId? ExplicitModel = null,
        [property: Id(8)] string[]? AttachmentPaths = null,
        [property: Id(9)] string? SystemDirective = null) : Signal;

    [GenerateSerializer, Signal("os.ai.turn.cancelled")]
    public sealed record AgentTurnCancelled(
        [property: Id(0)] string ConversationId,
        [property: Id(1)] string RunId,
        [property: Id(2)] NeuronId? ReplySink = null) : Signal;

    public enum SenderKind
    {
        Human = 0,
        Agent = 1,
        System = 2,
    }

    [GenerateSerializer, Immutable, Alias("os.ai.sender-identity")]
    public sealed record SenderIdentity(
        [property: Id(0)] string Id,
        [property: Id(1)] string DisplayName,
        [property: Id(2)] SenderKind Kind,
        [property: Id(3)] bool RoomScoped = false,
        [property: Id(4)] string? BrainId = null);

    [AttributeUsage(AttributeTargets.Interface | AttributeTargets.Method | AttributeTargets.Class, Inherited = false)]
    public sealed class RoomSafeAttribute : Attribute;

    public enum ThreadTrustPosture
    {
        OwnerTrusted = 0,
        CrossBrainShared = 1,
    }

    public enum ThreadKind
    {
        DirectAssistant = 0,
        SpecialistAssistant = 1,
        AgentSquad = 2,
        DirectFriendE2ee = 3,
        SharedGroupRoomE2ee = 4,
    }

    [GenerateSerializer, Alias("os.ai.entry-id"), JsonConverter(typeof(EntryIdJsonConverter))]
    public readonly record struct EntryId([property: Id(0)] string Value)
    {
        public override string ToString() => Value ?? string.Empty;
    }

    public sealed class EntryIdJsonConverter : JsonConverter<EntryId>
    {
        public override EntryId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => new(reader.GetString() ?? string.Empty);

        public override void Write(Utf8JsonWriter writer, EntryId value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.Value ?? string.Empty);

        public override EntryId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => new(reader.GetString() ?? string.Empty);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, EntryId value, JsonSerializerOptions options)
            => writer.WritePropertyName(value.Value ?? string.Empty);
    }

    [GenerateSerializer, Alias("os.ai.attachment-ref")]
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

    [GenerateSerializer, Alias("os.ai.call-transcript-line")]
    public sealed record CallTranscriptLineDto(
        [property: Id(0)] string Speaker,
        [property: Id(1)] string Text,
        [property: Id(2)] DateTimeOffset? At = null,
        [property: Id(3)] string? SpeakerId = null);

    [GenerateSerializer, Alias("os.ai.call-summary")]
    public sealed record CallSummaryDto(
        [property: Id(0)] string RoomId,
        [property: Id(1)] string Mode,
        [property: Id(2)] int DurationSeconds,
        [property: Id(3)] string[] Participants,
        [property: Id(4)] string[] ToolsUsed,
        [property: Id(5)] CallTranscriptLineDto[] Transcript,
        [property: Id(6)] DateTimeOffset StartedAt,
        [property: Id(7)] DateTimeOffset EndedAt);

    public static class ChatDefaults
    {
        public const string HistoryNeuronType = "chat.history";
        public const string HistoryDefaultKey = "default";
        public const string ThreadNeuronType = "chat.conversation";
        public const string ThreadKeyPrefix = "conversations/";
        public const string MainThreadId = "main";
        public const string AppName = "ino";
        public const string DefaultAgentId = "assistant";
        public const string DefaultAssistantDisplayName = "Ino";

        public static NeuronId HistoryId(BrainId brain) => new(brain, HistoryNeuronType, HistoryDefaultKey);
        public static NeuronId HistoryId(string brain) => new(new BrainId(brain), HistoryNeuronType, HistoryDefaultKey);
        public static NeuronId ThreadId(BrainId brain, ConversationId id) => new(brain, ThreadNeuronType, KeyOf(id));
        public static NeuronId ThreadId(BrainId brain, string threadId) => ThreadRef.Local(brain, threadId).ToNeuronId();
        public static string KeyOf(ConversationId id) => ThreadKeyPrefix + id.Value;

        public static string KeyOf(string threadId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
            var clean = threadId.Trim();
            return clean.StartsWith(ThreadKeyPrefix, StringComparison.Ordinal) ? clean : ThreadKeyPrefix + clean;
        }
    }

    [GenerateSerializer, Alias("os.ai.thread-ref")]
    public readonly record struct ThreadRef([property: Id(0)] BrainId Host, [property: Id(1)] string Key)
    {
        public const string KeyPrefix = ChatDefaults.ThreadKeyPrefix;

        public static ThreadRef From(NeuronId id) => new(id.Brain, id.Key);

        public static ThreadRef Local(BrainId host, string threadId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
            var clean = threadId.Trim();
            return new(host, clean.StartsWith(KeyPrefix, StringComparison.Ordinal) ? clean : KeyPrefix + clean);
        }

        public static bool TryParse(string? wire, out ThreadRef value)
        {
            value = default;
            if (string.IsNullOrWhiteSpace(wire)) { return false; }
            var trimmed = wire.Trim();
            var bar = trimmed.IndexOf('|');
            if (bar > 0)
            {
                var host = trimmed[..bar];
                var key = trimmed[(bar + 1)..];
                if (!BrainId.IsValid(host) || string.IsNullOrWhiteSpace(key)) { return false; }
                value = new ThreadRef(new BrainId(host), key);
                return true;
            }
            if (NeuronId.TryParse(trimmed, out var id)) { value = From(id); return true; }
            return false;
        }

        public string ShortKey => Key.StartsWith(KeyPrefix, StringComparison.Ordinal) ? Key[KeyPrefix.Length..] : Key;

        public NeuronId ToNeuronId() => new(Host, ChatDefaults.ThreadNeuronType, Key);

        public string ToWire() => $"{Host.Value}|{Key}";
    }
}

namespace IntoChat.Sdk.AI.Agents
{
    [GenerateSerializer, Alias("os.conversation-id")]
    public readonly partial record struct ConversationId
    {
        [Id(0)]
        public string Value { get; init; }

        private ConversationId(string value) => Value = value;

        public static ConversationId New() => new("c-" + Guid.NewGuid().ToString("N"));

        public bool IsCanonical => IsCanonicalValue(Value);

        public static bool IsCanonicalValue(string? value)
            => !string.IsNullOrEmpty(value) && CanonicalPattern().IsMatch(value);

        public static bool TryParse(string? value, out ConversationId id)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                id = default;
                return false;
            }

            var trimmed = value.Trim();
            if (trimmed.Contains('/', StringComparison.Ordinal)
                || trimmed.Contains('\\', StringComparison.Ordinal)
                || trimmed.Contains('\0', StringComparison.Ordinal))
            {
                id = default;
                return false;
            }

            id = new ConversationId(trimmed);
            return true;
        }

        public static ConversationId Parse(string value)
            => TryParse(value, out var id)
                ? id
                : throw new ArgumentException($"Invalid conversation id '{value}'.", nameof(value));

        public static ConversationId FromOrNew(string? value)
            => TryParse(value, out var id) && id.IsCanonical ? id : New();

        public override string ToString() => Value ?? string.Empty;

        [System.Text.RegularExpressions.GeneratedRegex("^c-[0-9a-f]{32}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
        private static partial System.Text.RegularExpressions.Regex CanonicalPattern();
    }
}
