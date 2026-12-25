using System.Text.Json;
using System.Text.Json.Serialization;
using Orleans;

namespace IntoChat.Chat.Contracts;

[GenerateSerializer, Alias("chat.contracts.entry-id"), JsonConverter(typeof(EntryIdJsonConverter))]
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

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ChatThreadAction>))]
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

[GenerateSerializer, Alias("chat.contracts.pinned-screen")]
public sealed record PinnedScreen(
    [property: Id(0)] string ScreenType,
    [property: Id(1)] string ScreenKey);

[AttributeUsage(AttributeTargets.Interface | AttributeTargets.Method | AttributeTargets.Class, Inherited = false)]
public sealed class RoomSafeAttribute : Attribute;

public static class ChatDefaults
{
    public const string ShelfNeuronType = IChatShelf.TypeName;
    public const string ShelfDefaultKey = IChatShelf.DefaultKey;
    public const string ThreadNeuronType = IConversation.TypeName;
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
}
