using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Engine;
using IntoChat.Modules.Behaviors;

namespace IntoChat.Chat;

[GenerateSerializer, Alias("conversation.entry-id"), JsonConverter(typeof(EntryIdJsonConverter))]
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

public enum ThreadTrustPosture
{
    OwnerTrusted = 0,
    CrossBrainShared = 1,
}

public enum ThreadKind
{
    DirectAssistant = 0,
    Squad = 1,
    DirectPerson = 2,
    SharedRoom = 3,
}

public enum Visibility
{
    Everyone = 0,
    Agents = 1,
    Owner = 2,
}

public enum ChatThreadAction
{
    Open = 0,
    Rename = 1,
    Archive = 2,
    Restore = 3,
    SetFavourite = 4,
    SetPinned = 5,
    SetFolder = 6,
    MarkRead = 7,
    Leave = 8,
    SelectModel = 9,
    ClearToday = 10,
}

public sealed record PinnedScreen(string ScreenType, string ScreenKey);

[AttributeUsage(AttributeTargets.Interface | AttributeTargets.Method | AttributeTargets.Class, Inherited = false)]
public sealed class RoomSafeAttribute : Attribute;

public static class ChatDefaults
{
    public const string ShelfNeuronType = "chat.shelf";
    public const string ShelfDefaultKey = "default";
    public const string ThreadNeuronType = "conversation";
    public const string ThreadKeyPrefix = "conversations/";
    public const string MainThreadId = "main";
    public const string AppName = "ino";
    public const string DefaultAgentId = "ino";

    public static NeuronId ShelfId(BrainId brain) => new(brain, ShelfNeuronType, ShelfDefaultKey);
    public static NeuronId ShelfId(string brain) => new(new BrainId(brain), ShelfNeuronType, ShelfDefaultKey);
    public static NeuronId ThreadId(BrainId brain, ConversationId id) => new(brain, ThreadNeuronType, KeyOf(id));
    public static NeuronId ThreadId(BrainId brain, string threadId) => ThreadRef.Local(brain, threadId).ToNeuronId();
    public static string KeyOf(ConversationId id) => ThreadKeyPrefix + id.Value;
    public static string KeyOf(string threadId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);
        var clean = threadId.Trim();
        return clean.StartsWith(ThreadKeyPrefix, StringComparison.Ordinal) ? clean : ThreadKeyPrefix + clean;
    }

    public static ISynapse[] SystemSynapses(BrainId brain)
    {
        var s = ShelfId(brain);
        return
        [
            Pin<ReadChatShelf>(s), Pin<ReadChatThread>(s), Pin<ReadChatConversation>(s), Pin<ReadChatPresence>(s),
            Pin<ListChatDirectory>(s), Pin<ReadChatDirectoryEntry>(s), Pin<ReadChatLastRevision>(s), Pin<ReadChatSeatedAgent>(s),
            Pin<SendChatMessage>(s), Pin<StopChatTurn>(s), Pin<RegenerateChatReply>(s), Pin<PostChatAssistantReply>(s),
            Pin<PostChatNote>(s), Pin<PostChatCallSummary>(s), Pin<RecordChatVoiceExchange>(s), Pin<NotifyChatCallActivity>(s),
            Pin<EditChatMessage>(s), Pin<DeleteChatMessage>(s), Pin<ReactChatMessage>(s), Pin<CreateChatSession>(s),
            Pin<CreateChatDm>(s), Pin<CreateChatRoom>(s), Pin<CreateChatDirectoryThread>(s), Pin<ConfigureChatThread>(s),
            Pin<SeatChatAgent>(s), Pin<InviteChatMembers>(s), Pin<RemoveChatMember>(s), Pin<ManageChatThread>(s),
            Pin<PinChatScreen>(s), Pin<ActOnChatPinnedScreen>(s), Pin<SetChatTyping>(s), Pin<HeartbeatChatPresence>(s),
            Pin<BeginChatReply>(s), Pin<StreamChatDelta>(s), Pin<CompleteChatReply>(s), Pin<FailChatReply>(s),
            Pin<RelayChatInvite>(s), Pin<RelayChatConversationInvite>(s), Pin<RelayChatRevisionChanged>(s),
            Pin<RelayChatRemoved>(s), Pin<RelayChatCallActivity>(s), Pin<AgentRequestRouted>(s),
        ];
    }

    private static WeightedSynapse Pin<TSignal>(NeuronId shelf) where TSignal : Signal
        => WeightedSynapse.Pin<TSignal>(
            new SynapseId($"sys:chat:{SignalName.Of<TSignal>()}"),
            NeuronTarget.All,
            (NeuronTarget)shelf);
}
