using System.Diagnostics.CodeAnalysis;
using Orleans;

namespace DigitalBrain;

[GenerateSerializer, Immutable]
public readonly record struct SynapseId : IParsable<SynapseId>
{
    public SynapseId(string value)
    {
        if (!IsValid(value)) { throw new ArgumentException($"Invalid SynapseId '{value}'.", nameof(value)); }
        Value = value;
    }

    [Id(0)]
    public string Value { get; }

    public bool IsEmpty => string.IsNullOrEmpty(Value);

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
            && value.Length <= 160
            && !BrainId.ContainsControl(value);

    public static SynapseId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid SynapseId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out SynapseId result)
    {
        result = IsValid(s) ? new SynapseId(s) : default;
        return !result.IsEmpty;
    }

    public override string ToString() => Value ?? string.Empty;
}
