using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;
using DigitalBrain.Vectors;

namespace DigitalBrain;

[JsonConverter(typeof(ParsableStringJsonConverter<NeuronType>))]
public readonly record struct NeuronType : IParsable<NeuronType>
{
    public NeuronType(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("NeuronType must be 1-128 printable characters without '/' or control characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static NeuronType Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var type) ? type : throw new FormatException($"'{s}' is not a valid NeuronType.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out NeuronType result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new NeuronType(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 128
           && !value.Any(static c => char.IsControl(c) || c == '/');

    public override string ToString() => Value ?? string.Empty;
}

[JsonConverter(typeof(ParsableStringJsonConverter<NeuronKey>))]
public readonly record struct NeuronKey : IParsable<NeuronKey>
{
    public NeuronKey(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("NeuronKey must be 1-256 printable characters without leading/trailing '/' or '//'.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static NeuronKey Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var key) ? key : throw new FormatException($"'{s}' is not a valid NeuronKey.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out NeuronKey result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new NeuronKey(s);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 256
           && !value.StartsWith('/')
           && !value.EndsWith('/')
           && !value.Contains("//", StringComparison.Ordinal)
           && !value.Any(char.IsControl);

    public override string ToString() => Value ?? string.Empty;
}

[JsonConverter(typeof(ParsableStringJsonConverter<NeuronId>))]
public readonly record struct NeuronId : IParsable<NeuronId>
{
    public NeuronId(BrainId brain, NeuronType type, NeuronKey key)
    {
        if (string.IsNullOrEmpty(brain.Value)) { throw new ArgumentException("NeuronId requires a valid BrainId.", nameof(brain)); }
        if (string.IsNullOrEmpty(type.Value)) { throw new ArgumentException("NeuronId requires a valid NeuronType.", nameof(type)); }
        if (string.IsNullOrEmpty(key.Value)) { throw new ArgumentException("NeuronId requires a valid NeuronKey.", nameof(key)); }
        Brain = brain;
        Type = type;
        Key = key;
    }

    public BrainId Brain { get; }

    public NeuronType Type { get; }

    public NeuronKey Key { get; }

    public static NeuronId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id)
            ? id
            : throw new FormatException($"'{s}' is not a valid NeuronId (expected 'brain/type/key').");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out NeuronId result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s)) { return false; }
        var first = s.IndexOf('/', StringComparison.Ordinal);
        if (first <= 0) { return false; }
        var second = s.IndexOf('/', first + 1);
        if (second <= first + 1 || second >= s.Length - 1) { return false; }

        if (!BrainId.TryParse(s[..first], provider, out var brain)
            || !NeuronType.TryParse(s[(first + 1)..second], provider, out var type)
            || !NeuronKey.TryParse(s[(second + 1)..], provider, out var key))
        {
            return false;
        }

        result = new NeuronId(brain, type, key);
        return true;
    }

    public override string ToString() => Type.Value is null ? string.Empty : $"{Brain.Value}/{Type.Value}/{Key.Value}";
}

[JsonConverter(typeof(SingleScalarJsonConverter<ActivationThreshold>))]
public readonly record struct ActivationThreshold : IScalarValue<ActivationThreshold, float>
{
    public ActivationThreshold(float value)
    {
        if (float.IsNaN(value) || value <= 0f || value >= 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "ActivationThreshold must lie strictly inside the tanh interval (0, 1).");
        }

        Value = value;
    }

    public float Value { get; }

    public static ActivationThreshold CreateChecked(float value) => new(value);

    public bool IsReachedBy(float squashedActivation) => squashedActivation >= Value;
}

public readonly record struct NeuronDescriptor(
    NeuronId Id,
    ActivationThreshold EffectiveThreshold,
    EmbeddingVector? Meaning = null)
{
    public static NeuronDescriptor FromNeuron(INeuron neuron, ActivationThreshold defaultThreshold)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        return new NeuronDescriptor(
            neuron.Id,
            neuron.Threshold ?? defaultThreshold,
            (neuron as ISemanticNeuron)?.Meaning);
    }

    public static NeuronDescriptor Unmounted(NeuronId id, ActivationThreshold defaultThreshold)
        => new(id, defaultThreshold);
}
