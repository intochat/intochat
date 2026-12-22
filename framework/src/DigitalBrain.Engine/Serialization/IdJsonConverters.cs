using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Engine.Serialization;

internal static class IdJsonConverterHelper
{
    public static T Read<T>(ref Utf8JsonReader reader, string typeName) where T : struct, IParsable<T>
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException($"Expected a JSON string token for {typeName}.");
        }

        var text = reader.GetString();
        return T.TryParse(text, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new JsonException($"'{text}' is not a valid {typeName}.");
    }

    public static void Write<T>(Utf8JsonWriter writer, T value) where T : struct
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

public sealed class BrainIdJsonConverter : JsonConverter<BrainId>
{
    public override BrainId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => IdJsonConverterHelper.Read<BrainId>(ref reader, nameof(BrainId));

    public override void Write(Utf8JsonWriter writer, BrainId value, JsonSerializerOptions options)
        => IdJsonConverterHelper.Write(writer, value);
}

public sealed class NeuronIdJsonConverter : JsonConverter<NeuronId>
{
    public override NeuronId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => IdJsonConverterHelper.Read<NeuronId>(ref reader, nameof(NeuronId));

    public override void Write(Utf8JsonWriter writer, NeuronId value, JsonSerializerOptions options)
        => IdJsonConverterHelper.Write(writer, value);
}

public sealed class SynapseIdJsonConverter : JsonConverter<SynapseId>
{
    public override SynapseId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => IdJsonConverterHelper.Read<SynapseId>(ref reader, nameof(SynapseId));

    public override void Write(Utf8JsonWriter writer, SynapseId value, JsonSerializerOptions options)
        => IdJsonConverterHelper.Write(writer, value);
}

public sealed class CauseIdJsonConverter : JsonConverter<CauseId>
{
    public override CauseId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => IdJsonConverterHelper.Read<CauseId>(ref reader, nameof(CauseId));

    public override void Write(Utf8JsonWriter writer, CauseId value, JsonSerializerOptions options)
        => IdJsonConverterHelper.Write(writer, value);
}

public sealed class KnowledgeIdJsonConverter : JsonConverter<KnowledgeId>
{
    public override KnowledgeId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => IdJsonConverterHelper.Read<KnowledgeId>(ref reader, nameof(KnowledgeId));

    public override void Write(Utf8JsonWriter writer, KnowledgeId value, JsonSerializerOptions options)
        => IdJsonConverterHelper.Write(writer, value);
}

public sealed class NeuronTargetJsonConverter : JsonConverter<NeuronTarget>
{
    public override NeuronTarget Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { throw new JsonException("Expected a JSON object for NeuronTarget."); }
        string? type = null;
        string? key = null;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) { continue; }
            var name = reader.GetString();
            _ = reader.Read();
            if (string.Equals(name, "type", StringComparison.OrdinalIgnoreCase)) { type = reader.GetString(); }
            else if (string.Equals(name, "key", StringComparison.OrdinalIgnoreCase)) { key = reader.GetString(); }
            else { reader.Skip(); }
        }

        return new NeuronTarget(type, key);
    }

    public override void Write(Utf8JsonWriter writer, NeuronTarget value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        if (value.Type is not null) { writer.WriteString("type", value.Type); }
        if (value.Key is not null) { writer.WriteString("key", value.Key); }
        writer.WriteEndObject();
    }
}

public sealed class OutcomeJsonConverter : JsonConverter<Outcome>
{
    public override Outcome Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.Number ? new Outcome(reader.GetSingle()) : throw new JsonException("Expected JSON number for Outcome.");

    public override void Write(Utf8JsonWriter writer, Outcome value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Valence);
    }
}
