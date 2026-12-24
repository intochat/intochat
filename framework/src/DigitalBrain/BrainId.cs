using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using Orleans;

namespace DigitalBrain;

[GenerateSerializer, Immutable]
public readonly record struct BrainId : IParsable<BrainId>
{
    private static readonly SearchValues<char> Disallowed = SearchValues.Create("!?*<>|\"/\\:");

    public BrainId(string value)
    {
        if (!IsValid(value)) { throw new ArgumentException($"Invalid BrainId '{value}'.", nameof(value)); }
        Value = value;
    }

    [Id(0)]
    public string Value { get; }

    public bool IsEmpty => string.IsNullOrEmpty(Value);

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
            && value.Length <= 200
            && !value.AsSpan().ContainsAny(Disallowed)
            && !ContainsControl(value);

    public static BrainId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid BrainId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out BrainId result)
    {
        result = IsValid(s) ? new BrainId(s) : default;
        return !result.IsEmpty;
    }

    public override string ToString() => Value ?? string.Empty;

    internal static bool ContainsControl(ReadOnlySpan<char> span)
    {
        foreach (var ch in span)
        {
            if (char.IsControl(ch)) { return true; }
        }

        return false;
    }
}
