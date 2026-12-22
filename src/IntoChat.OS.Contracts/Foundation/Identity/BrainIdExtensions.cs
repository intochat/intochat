using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

public static class BrainIdExtensions
{
    extension(BrainId brain)
    {
        public static BrainId Kernel => new("@kernel");

        public static BrainId System(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return new BrainId(name[0] == '@' ? name : "@" + name);
        }

        public bool IsSystem => brain.Value is ['@', ..];

        public static bool TryParse([NotNullWhen(true)] string? text, out BrainId id)
            => BrainId.TryParse(text, null, out id);

        public static bool TryParseUserOrSystem([NotNullWhen(true)] string? text, out BrainId id)
            => BrainId.TryParse(text, null, out id);
    }

    extension(CauseId)
    {
        public static CauseId New()
            => new(BitConverter.ToUInt128(Guid.NewGuid().ToByteArray()));
    }
}

public sealed class BrainIdJsonConverter : JsonConverter<BrainId>
{
    public override BrainId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return string.IsNullOrEmpty(value) ? default : BrainId.Parse(value, null);
    }

    public override void Write(Utf8JsonWriter writer, BrainId value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.Value ?? string.Empty);

    public override BrainId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return string.IsNullOrEmpty(value) ? default : BrainId.Parse(value, null);
    }

    public override void WriteAsPropertyName(Utf8JsonWriter writer, BrainId value, JsonSerializerOptions options)
        => writer.WritePropertyName(value.Value ?? string.Empty);
}
