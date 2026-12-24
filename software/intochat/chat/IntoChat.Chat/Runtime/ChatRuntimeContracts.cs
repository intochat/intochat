using System.Text.Json.Serialization;
using IntoChat.Chat.Contracts;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;
using IntoChat.UI;

namespace IntoChat.Chat
{

public sealed record LoggedEntry(
    long Revision,
    ConversationEntry Entry,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CallSummaryDto? CallSummary = null);

public interface IConversationStore
{
    ValueTask<LoggedEntry> AppendAsync(BrainId brain, ConversationId conversation, long revision, ConversationEntry entry, CancellationToken ct = default);
    ValueTask<LoggedEntry[]> ReadAsync(BrainId brain, ConversationId conversation, long? sinceRevision = null, int? limit = null, CancellationToken ct = default);
    ValueTask<LoggedEntry?> UpdateSaidAsync(BrainId brain, ConversationId conversation, EntryId target, long nextRevision, Func<Said, Said> mutate, CancellationToken ct = default);
}

public sealed record AgentTurnRequest(
    string AgentHandle,
    string ConversationKey,
    string UserMessage,
    string? MessageId = null,
    bool IsWatchdogFallback = false,
    string? ModelId = null,
    string? OriginPersonAccount = null);

public sealed record AgentTurnOutcome(
    bool Succeeded,
    string? ReplyMessageId = null,
    string? Error = null);

public interface IConversationTurnRunner
{
    Task<AgentTurnOutcome> ExecuteTurnAsync(
        IBrain brain,
        INeuronContext context,
        NeuronId threadNeuronId,
        AgentTurnRequest request,
        CancellationToken ct = default);

    void CancelTurn(NeuronId threadNeuronId, string runId);
}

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
    public ModelChoice? ModelChoice { get; init; }
    public SeatedAgentSummary[] SeatedAgents { get; init; } = [];
    public string? LeadAgentId { get; init; }
    public PinnedScreen[]? PinnedScreens { get; init; }
    public string[] PresentAccounts { get; init; } = [];
    public string? HandoffLimitNotice { get; init; }
    public bool Archived { get; init; }
}

[Signal("chat.conversation.read")]
public sealed record ReadChatConversation(string ThreadId, long? SinceRevision = null) : Signal;

[Signal("chat.conversation.snapshot")]
public sealed record ChatConversationSnapshot(ConversationView View) : Signal;

[Signal("chat.thread.seated-agent.read")]
public sealed record ReadChatSeatedAgent(string ThreadId, string AgentId) : Signal;

[Signal("chat.thread.seated-agent.snapshot")]
public sealed record ChatSeatedAgentSnapshot(AgentDefinition? Definition) : Signal;

[Signal("chat.thread.seat-agent")]
public sealed record SeatChatAgent(string ThreadId, string AgentId, AgentDefinition Definition) : Signal;

[Signal("ai.agent.request-routed")]
public sealed record AgentRequestRouted(
    string TargetHandle,
    string Text,
    string? EntryId = null,
    string? ModelId = null,
    string? OriginPersonAccount = null,
    string? ConversationId = null) : Signal;

[Signal("calls.room.state-changed")]
public sealed record CallRoomStateChanged(bool Active, string? ConversationId = null) : Signal;

public sealed record ModelRoleBinding(ModelRole Role, ModelId Model);

public sealed record UserSettingsState(
    string? DefaultModel = null,
    ModelRoleBinding[]? Roles = null,
    string? DisplayName = null);

public interface IUserSettings
{
    Task<UserSettingsState> Read(CancellationToken ct = default);
    Task SetRole(ModelRole role, ModelId model);
}

public sealed record ProfileState(
    string? DisplayName = null,
    string? Handle = null,
    string? AvatarUrl = null);

public interface IProfile
{
    Task<ProfileState> Read(CancellationToken ct = default);
}

public interface INotificationsInbox
{
    static NeuronId Key(string brainId) => new(new BrainId(brainId), "notifications.inbox", "inbox");
    Task SendAsync(object request, CancellationToken ct = default);
}

internal static class InoSoftware
{
    public const string ModuleName = "ino";
}

internal static class InoAssistantDefinition
{
    public const string DefaultAgentId = "ino";
    public const string DefaultHandle = "ino";

    public static AgentDefinition For(UserSettingsState? settings, ModelId? explicitModel = null)
    {
        _ = settings;
        _ = explicitModel;
        return new AgentDefinition
        {
            DisplayName = "Ino",
            Handle = DefaultHandle,
            Instructions = "You are Ino, the personal AI assistant in IntoChat.",
        };
    }
}
}

namespace IntoChat.Modules.AI.Attachments
{
    using IntoChat.Chat.Contracts;

    internal static class AttachmentValidator
    {
        public const long MaxTotalTurnAttachmentBytes = 50L * 1024 * 1024;
        public const int MaxAttachmentsPerTurn = 10;

        public sealed record AttachmentDescriptor(string Kind, string MediaType, long SizeBytes)
        {
            public void EnsureValidStoredSize(string id)
            {
                if (SizeBytes < 0 || SizeBytes > MaxTotalTurnAttachmentBytes)
                {
                    throw new ArgumentException($"Attachment '{id}' exceeds the maximum allowed size.");
                }
            }
        }

        public static void ValidateTurnAttachments(AttachmentRef[] attachments)
        {
            ArgumentNullException.ThrowIfNull(attachments);
            if (attachments.Length > MaxAttachmentsPerTurn)
            {
                throw new ArgumentException($"At most {MaxAttachmentsPerTurn} attachments are allowed per turn.", nameof(attachments));
            }
        }

        public static string SanitizeFileName(string fileName)
            => string.IsNullOrWhiteSpace(fileName) ? "attachment" : Path.GetFileName(fileName.Trim());

        public static string NormalizeMediaType(string mediaType)
            => string.IsNullOrWhiteSpace(mediaType) ? "application/octet-stream" : mediaType.Trim().ToLowerInvariant();
    }

    internal sealed record StoredAttachmentMetadata(
        string Id,
        string Kind,
        string FileName,
        string MediaType,
        long SizeBytes,
        int? DurationMs,
        string? Transcript,
        string? Sha256);

    internal abstract class FileAttachmentStore
    {
        public abstract Task<StoredAttachmentMetadata?> TryReadMetadataAsync(BrainId brain, string attachmentId, CancellationToken ct = default);
        public abstract Task<byte[]?> TryReadBytesAsync(BrainId brain, string attachmentId, CancellationToken ct = default);
    }

    internal abstract class SharedAttachmentRelay
    {
        public abstract bool IsAvailable { get; }
        public abstract Task<AttachmentRef> SealAndUploadAsync(
            BrainId senderBrain,
            AttachmentRef attachment,
            IReadOnlyList<(BrainId BrainId, IntoChat.Invocation.BrainPublicKeys PublicKeys)> recipients,
            CancellationToken ct = default);
        public abstract Task<(AttachmentRef Saved, byte[]? Bytes)> DownloadAndUnsealAsync(
            BrainId receiverBrain,
            AttachmentRef attachment,
            object senderKeys,
            string? maskedTranscript,
            bool persistToLocalStore = true,
            ConversationId? conversationId = null,
            CancellationToken ct = default);
    }
}

