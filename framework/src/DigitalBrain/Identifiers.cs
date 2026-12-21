using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;

namespace DigitalBrain;

internal static class IdGuard
{
    public static bool IsPrintable([NotNullWhen(true)] string? value, int maxLength)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && !HasControlChar(value);

    public static bool HasControlChar(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i])) { return true; }
        }

        return false;
    }

    public static bool IsValidNeuronType([NotNullWhen(true)] string? value)
        => IsPrintable(value, 128) && !value.Contains('/', StringComparison.Ordinal);

    public static bool IsValidNeuronKey([NotNullWhen(true)] string? value)
        => IsPrintable(value, 256)
            && !value.StartsWith('/')
            && !value.EndsWith('/')
            && !value.Contains("//", StringComparison.Ordinal);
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

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrEmpty(Value);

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

[JsonConverter(typeof(ParsableStringJsonConverter<NeuronId>))]
public readonly record struct NeuronId : IParsable<NeuronId>
{
    public NeuronId(BrainId brain, string type, string key)
    {
        if (brain.IsEmpty) { throw new ArgumentException("NeuronId requires a valid BrainId.", nameof(brain)); }
        if (!IdGuard.IsValidNeuronType(type)) { throw new ArgumentException("NeuronId type must be 1-128 printable characters without '/'.", nameof(type)); }
        if (!IdGuard.IsValidNeuronKey(key)) { throw new ArgumentException("NeuronId key must be 1-256 printable characters without leading/trailing '/' or '//'.", nameof(key)); }

        Brain = brain;
        Type = type;
        Key = key;
    }

    public BrainId Brain { get; }

    public string Type { get; }

    public string Key { get; }

    [JsonIgnore]
    public bool IsEmpty => Brain.IsEmpty;

    public static NeuronId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid NeuronId (expected 'brain/type/key').");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out NeuronId result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s)) { return false; }

        var firstSlash = s.IndexOf('/');
        if (firstSlash <= 0) { return false; }

        var secondSlash = s.IndexOf('/', firstSlash + 1);
        if (secondSlash <= firstSlash + 1 || secondSlash >= s.Length - 1) { return false; }

        var brainText = s[..firstSlash];
        var typeText = s[(firstSlash + 1)..secondSlash];
        var keyText = s[(secondSlash + 1)..];
        if (!BrainId.TryParse(brainText, provider, out var brain)
            || !IdGuard.IsValidNeuronType(typeText)
            || !IdGuard.IsValidNeuronKey(keyText))
        {
            return false;
        }

        result = new NeuronId(brain, typeText, keyText);
        return true;
    }

    public override string ToString() => IsEmpty ? string.Empty : $"{Brain.Value}/{Type}/{Key}";
}

[JsonConverter(typeof(ParsableStringJsonConverter<SynapseId>))]
public readonly record struct SynapseId : IParsable<SynapseId>
{
    public SynapseId(string value)
    {
        if (!IsValid(value)) { throw new ArgumentException("SynapseId must be 1-160 printable characters.", nameof(value)); }
        Value = value;
    }

    public string Value { get; }

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrEmpty(Value);

    public static SynapseId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid SynapseId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out SynapseId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new SynapseId(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value) => IdGuard.IsPrintable(value, 160);

    public override string ToString() => Value ?? string.Empty;
}
