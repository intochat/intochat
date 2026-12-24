using System.Diagnostics.CodeAnalysis;
using Orleans;
using Orleans.Runtime;

namespace DigitalBrain;

[GenerateSerializer, Immutable]
public readonly record struct NeuronId : IParsable<NeuronId>
{
    public NeuronId(BrainId brain, string type, string key)
    {
        if (brain.IsEmpty) { throw new ArgumentException("NeuronId requires a valid BrainId.", nameof(brain)); }
        if (!IsValidType(type)) { throw new ArgumentException("Invalid NeuronId type.", nameof(type)); }
        if (!IsValidKey(key)) { throw new ArgumentException("Invalid NeuronId key.", nameof(key)); }
        Brain = brain;
        Type = type;
        Key = key;
    }

    [Id(0)]
    public BrainId Brain { get; }

    [Id(1)]
    public string Type { get; }

    [Id(2)]
    public string Key { get; }

    public static NeuronId For<T>(BrainId brain, string key = "default") where T : class
        => new(brain, typeof(T).Name, key);

    public bool IsEmpty => Brain.IsEmpty;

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
            || !IsValidType(typeText)
            || !IsValidKey(keyText))
        {
            return false;
        }

        result = new NeuronId(brain, typeText, keyText);
        return true;
    }

    public GrainId ToGrainId()
        => IsEmpty
            ? throw new InvalidOperationException("Cannot convert an empty NeuronId to a GrainId.")
            : GrainId.Create(Type, $"{Brain.Value}/{Key}");

    public static bool TryFromGrainId(GrainId grainId, out NeuronId result)
    {
        result = default;
        var type = grainId.Type.ToString();
        var key = grainId.Key.ToString();
        if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        if (TryParse(key, null, out result))
        {
            return true;
        }

        var slash = key.IndexOf('/');
        if (slash <= 0 || slash >= key.Length - 1)
        {
            return false;
        }

        var brainText = key[..slash];
        var entityKey = key[(slash + 1)..];
        if (!BrainId.TryParse(brainText, null, out var brain)
            || !IsValidType(type)
            || !IsValidKey(entityKey))
        {
            return false;
        }

        result = new NeuronId(brain, type, entityKey);
        return true;
    }

    public override string ToString() => IsEmpty ? string.Empty : $"{Brain.Value}/{Type}/{Key}";

    internal static bool IsValidType([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
            && value.Length <= 128
            && !value.Contains('/', StringComparison.Ordinal)
            && !BrainId.ContainsControl(value);

    internal static bool IsValidKey([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
            && value.Length <= 256
            && !value.StartsWith('/')
            && !value.EndsWith('/')
            && !value.Contains("//", StringComparison.Ordinal)
            && !BrainId.ContainsControl(value);
}
