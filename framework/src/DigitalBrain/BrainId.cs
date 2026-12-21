using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;

namespace DigitalBrain;

public enum AuthorityRing : byte
{
    Kernel = 0,
    Owner = 1,
    Imported = 2,
}

internal static class IdGuard
{
    public static bool IsPrintable([NotNullWhen(true)] string? value, int maxLength)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && !HasControlChar(value);

    public static bool IsNoWhitespace([NotNullWhen(true)] string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength) { return false; }
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsControl(c) || char.IsWhiteSpace(c)) { return false; }
        }

        return true;
    }

    public static bool HasControlChar(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i])) { return true; }
        }

        return false;
    }
}

[JsonConverter(typeof(ParsableStringJsonConverter<BrainId>))]
public readonly record struct BrainId : IParsable<BrainId>
{
    private const string DisallowedCharactersText = "!?*<>|\"/\\:";
    private static readonly SearchValues<char> DisallowedChars = SearchValues.Create(DisallowedCharactersText);

    public BrainId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException($"BrainId must be 1-200 printable characters and exclude '{DisallowedCharactersText}'.", nameof(value));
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
        => IdGuard.IsPrintable(value, 200) && !value.AsSpan().ContainsAny(DisallowedChars);

    public override string ToString() => Value ?? string.Empty;
}

[JsonConverter(typeof(ParsableStringJsonConverter<PackId>))]
public readonly record struct PackId : IParsable<PackId>
{
    public PackId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("PackId must be 1-160 printable non-whitespace characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static PackId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid PackId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out PackId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new PackId(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value) => IdGuard.IsNoWhitespace(value, 160);

    public override string ToString() => Value ?? string.Empty;
}
