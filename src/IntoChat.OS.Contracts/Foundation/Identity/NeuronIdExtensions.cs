using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

public static class NeuronIdExtensions
{
    extension(NeuronId id)
    {
        public static NeuronId Parse(string text)
            => NeuronId.Parse(text, null);

        public static bool TryParse([NotNullWhen(true)] string? text, out NeuronId result)
            => NeuronId.TryParse(text, null, out result);

        public void Deconstruct(out BrainId brain, out string type, out string key)
        {
            brain = id.Brain;
            type = id.Type;
            key = id.Key;
        }
    }
}

public sealed class NeuronIdJsonConverter : JsonConverter<NeuronId>
{
    public override NeuronId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return string.IsNullOrEmpty(value) ? default : NeuronId.Parse(value, null);
    }

    public override void Write(Utf8JsonWriter writer, NeuronId value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());

    public override NeuronId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return string.IsNullOrEmpty(value) ? default : NeuronId.Parse(value, null);
    }

    public override void WriteAsPropertyName(Utf8JsonWriter writer, NeuronId value, JsonSerializerOptions options)
        => writer.WritePropertyName(value.ToString());
}
