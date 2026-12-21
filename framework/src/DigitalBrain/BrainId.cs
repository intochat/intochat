using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(ParsableStringJsonConverter<BrainId>))]
public readonly record struct BrainId : IParsable<BrainId>
{
    private const string DisallowedCharactersText = "!?*<>|\"/\\:";
    private static readonly SearchValues<char> DisallowedChars = SearchValues.Create(DisallowedCharactersText);

    public BrainId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException(
                $"BrainId must be 1-200 printable characters and exclude '{DisallowedCharactersText}'.",
                nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static BrainId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid BrainId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out BrainId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new BrainId(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 200
           && !value.AsSpan().ContainsAny(DisallowedChars)
           && !value.Any(char.IsControl);

    public override string ToString() => Value ?? string.Empty;
}
