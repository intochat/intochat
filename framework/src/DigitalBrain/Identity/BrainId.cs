using DigitalBrain.Brains;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(BrainIdJsonConverter))]
public readonly record struct BrainId
{
    private static readonly SearchValues<char> DisallowedCompoundChars = SearchValues.Create("!?*<>|\"@");
    public static BrainId Kernel { get; } = System("kernel");

    public BrainId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("A brain id has 1-200 characters without control characters, '/', '\\', ':' or a leading '@'.", nameof(value));
        }
        Value = value;
    }

    private BrainId(string value, bool system)
    {
        _ = system;
        Value = value;
    }

    public string Value { get; }

    public bool IsSystem => Value is ['@', ..];

    public static BrainId System(string name)
    {
        if (!IsValid(name) || name.Length > 199)
        {
            throw new ArgumentException("A system scope name follows the brain id rule.", nameof(name));
        }
        return new BrainId("@" + name, system: true);
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= 200 && value[0] != '@'
            && !value.Any(c => char.IsControl(c) || c is '/' or '\\' or ':');

    internal static bool IsValidUserOrSystem([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value) && value[0] == '@'
            ? value.Length <= 200 && IsValid(value[1..]) && !value.AsSpan(1).ContainsAny(DisallowedCompoundChars)
            : IsValid(value) && !value.AsSpan().ContainsAny(DisallowedCompoundChars);

    internal static bool TryParseUserOrSystem([NotNullWhen(true)] string? value, out BrainId brain)
    {
        brain = default;
        if (!IsValidUserOrSystem(value))
        {
            return false;
        }

        brain = value[0] == '@' ? System(value[1..]) : new BrainId(value);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}

public sealed class BrainIdJsonConverter : JsonConverter<BrainId>
{
    public override BrainId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("A brain id must be a JSON string.");
        }
        var text = reader.GetString();
        if (string.IsNullOrEmpty(text))
        {
            return default;
        }
        if (text[0] == '@' && text.Length <= 200 && BrainId.IsValid(text[1..]))
        {
            return BrainId.System(text[1..]);
        }
        return BrainId.IsValid(text)
            ? new BrainId(text)
            : throw new JsonException("A brain id has 1-200 characters without control characters, '/', '\\', ':' or a leading '@'.");
    }

    public override void Write(Utf8JsonWriter writer, BrainId value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}
