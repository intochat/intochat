using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(BrainIdJsonConverter))]
public readonly record struct BrainId
{
    private static readonly SearchValues<char> DisallowedChars = SearchValues.Create("!?*<>|\"@/\\:");

    public static BrainId Kernel { get; } = System("kernel");

    public BrainId(string value)
    {
        if (!IsValidUserBrainId(value))
        {
            throw new ArgumentException("A user brain id must be 1-200 printable characters without '@', '/', '\\', or ':'.", nameof(value));
        }

        Value = value;
    }

    private BrainId(string systemValue, bool isSystem)
    {
        _ = isSystem;
        Value = systemValue;
    }

    public string Value { get; }

    public bool IsSystem => Value is ['@', ..];

    public static BrainId System(string systemName)
    {
        if (!IsValidUserBrainId(systemName) || systemName.Length > 199)
        {
            throw new ArgumentException("A system brain name must follow the brain id character rules.", nameof(systemName));
        }

        return new BrainId("@" + systemName, isSystem: true);
    }

    public static bool IsValidUserBrainId([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 200
           && !value.AsSpan().ContainsAny(DisallowedChars)
           && !value.Any(char.IsControl);

    public static bool TryParse([NotNullWhen(true)] string? text, out BrainId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        if (text[0] == '@' && text.Length > 1 && IsValidUserBrainId(text[1..]))
        {
            id = System(text[1..]);
            return true;
        }

        if (IsValidUserBrainId(text))
        {
            id = new BrainId(text);
            return true;
        }

        return false;
    }

    public override string ToString() => Value ?? string.Empty;
}

public sealed class BrainIdJsonConverter : JsonConverter<BrainId>
{
    public override BrainId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return BrainId.TryParse(text, out var id)
            ? id
            : throw new JsonException($"'{text}' is not a valid BrainId.");
    }

    public override void Write(Utf8JsonWriter writer, BrainId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
