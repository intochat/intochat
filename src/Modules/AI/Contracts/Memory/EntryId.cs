using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Flutter.Conversations;

// Lives in the AI context (memory names it) under its original namespace and assembly: the namespace is its wire identity (#642).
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
