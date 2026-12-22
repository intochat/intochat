using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

internal static class IdGuard
{
    public static bool IsPrintable([NotNullWhen(true)] string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength) { return false; }
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i])) { return false; }
        }

        return true;
    }

    public static bool IsValidNeuronType([NotNullWhen(true)] string? value)
        => IsPrintable(value, 128) && !value.Contains('/', StringComparison.Ordinal);

    public static bool IsValidNeuronKey([NotNullWhen(true)] string? value)
        => IsPrintable(value, 256)
            && !value.StartsWith('/')
            && !value.EndsWith('/')
            && !value.Contains("//", StringComparison.Ordinal);
}

public sealed class ParsableStringJsonConverter<T> : JsonConverter<T>
    where T : struct, IParsable<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String) { throw new JsonException($"Expected JSON string for {typeof(T).Name}."); }
        var text = reader.GetString();
        return T.TryParse(text, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new JsonException($"'{text}' is not a valid {typeof(T).Name}.");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString() ?? string.Empty);
    }
}

[JsonConverter(typeof(ParsableStringJsonConverter<BrainId>))]
public readonly record struct BrainId : IParsable<BrainId>
{
    private const string DisallowedCharsText = "!?*<>|\"/\\:";
    private static readonly SearchValues<char> DisallowedChars = SearchValues.Create(DisallowedCharsText);

    public BrainId(string value)
    {
        if (!IsValid(value)) { throw new ArgumentException($"Invalid BrainId '{value}'.", nameof(value)); }
        Value = value;
    }

    public string Value { get; }
    [JsonIgnore] public bool IsEmpty => string.IsNullOrEmpty(Value);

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
        if (!IdGuard.IsValidNeuronType(type)) { throw new ArgumentException("Invalid NeuronId type.", nameof(type)); }
        if (!IdGuard.IsValidNeuronKey(key)) { throw new ArgumentException("Invalid NeuronId key.", nameof(key)); }
        Brain = brain;
        Type = type;
        Key = key;
    }

    public BrainId Brain { get; }
    public string Type { get; }
    public string Key { get; }
    [JsonIgnore] public bool IsEmpty => Brain.IsEmpty;

    public static NeuronId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid NeuronId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out NeuronId result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s)) { return false; }
        var first = s.IndexOf('/');
        var second = first > 0 ? s.IndexOf('/', first + 1) : -1;
        if (second <= first + 1 || second >= s.Length - 1) { return false; }

        var brainText = s[..first];
        var typeText = s[(first + 1)..second];
        var keyText = s[(second + 1)..];
        if (!BrainId.TryParse(brainText, provider, out var brain)
            || !IdGuard.IsValidNeuronType(typeText)
            || !IdGuard.IsValidNeuronKey(keyText)) { return false; }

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
        if (!IdGuard.IsPrintable(value, 160)) { throw new ArgumentException("Invalid SynapseId.", nameof(value)); }
        Value = value;
    }

    public string Value { get; }
    [JsonIgnore] public bool IsEmpty => string.IsNullOrEmpty(Value);

    public static SynapseId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid SynapseId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out SynapseId result)
    {
        result = default;
        if (!IdGuard.IsPrintable(s, 160)) { return false; }
        result = new SynapseId(s);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}

[JsonConverter(typeof(ParsableStringJsonConverter<CauseId>))]
public readonly record struct CauseId : IParsable<CauseId>
{
    public CauseId(string value)
    {
        if (!IdGuard.IsPrintable(value, 128)) { throw new ArgumentException("Invalid CauseId.", nameof(value)); }
        Value = value;
    }

    public string Value { get; }
    [JsonIgnore] public bool IsEmpty => string.IsNullOrEmpty(Value);

    public static CauseId FromSignal(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        Span<byte> hash = stackalloc byte[32];
        _ = SHA256.HashData(Encoding.UTF8.GetBytes($"{SignalTypes.Of(signal)}:{signal}"), hash);
        return new CauseId(Convert.ToHexStringLower(hash[..16]));
    }

    public static CauseId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid CauseId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out CauseId result)
    {
        result = default;
        if (!IdGuard.IsPrintable(s, 128)) { return false; }
        result = new CauseId(s);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}

public readonly record struct NeuronTarget
{
    [JsonConstructor]
    public NeuronTarget(string? type, string? key)
    {
        if (type is null && key is not null) { throw new ArgumentException("NeuronTarget requires type when key is set.", nameof(key)); }
        if ((type is not null && !IdGuard.IsValidNeuronType(type)) || (key is not null && !IdGuard.IsValidNeuronKey(key))) { throw new ArgumentException("Invalid NeuronTarget."); }
        Type = type; Key = key;
    }

    public string? Type { get; }
    public string? Key { get; }
    public static NeuronTarget All => default;

    public static NeuronTarget Of(NeuronId id)
        => id.IsEmpty ? throw new ArgumentException("NeuronId cannot be empty.", nameof(id)) : new(id.Type, id.Key);

    public static NeuronTarget Of(INeuron neuron) => Of((neuron ?? throw new ArgumentNullException(nameof(neuron))).Id);

    public static NeuronTarget OfAddress(string type, string key)
        => !IdGuard.IsValidNeuronType(type) || !IdGuard.IsValidNeuronKey(key)
            ? throw new ArgumentException("Invalid NeuronTarget address.")
            : new(type, key);

    public static NeuronTarget OfType(string type)
        => !IdGuard.IsValidNeuronType(type)
            ? throw new ArgumentException("Invalid NeuronTarget type.", nameof(type))
            : new(type, null);

    public bool Matches(NeuronId id)
        => !id.IsEmpty
            && (Type is null || string.Equals(Type, id.Type, StringComparison.Ordinal))
            && (Key is null || string.Equals(Key, id.Key, StringComparison.Ordinal));

    public static implicit operator NeuronTarget(NeuronId id) => Of(id);
}

public readonly record struct Outcome
{
    public Outcome(float valence)
    {
        if (!float.IsFinite(valence) || valence < -1f || valence > 1f) { throw new ArgumentOutOfRangeException(nameof(valence)); }
        Valence = valence;
    }

    public float Valence { get; }
    public static Outcome Success => new(1f);
    public static Outcome Failure => new(-1f);
    public static Outcome Neutral => new(0f);
    public static Outcome FromValence(float valence) => new(valence);
}
