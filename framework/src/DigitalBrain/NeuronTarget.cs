using Orleans;

namespace DigitalBrain;

[GenerateSerializer, Immutable]
public readonly record struct NeuronTarget
{
    public NeuronTarget(string? type, string? key = null)
    {
        if (type is null && key is not null)
        {
            throw new ArgumentException("NeuronTarget requires type when key is set.", nameof(key));
        }

        if ((type is not null && !NeuronId.IsValidType(type)) || (key is not null && !NeuronId.IsValidKey(key)))
        {
            throw new ArgumentException("Invalid NeuronTarget.");
        }

        Type = type;
        Key = key;
    }

    [Id(0)]
    public string? Type { get; }

    [Id(1)]
    public string? Key { get; }

    public static NeuronTarget All => default;

    public static NeuronTarget OfType(string type)
        => NeuronId.IsValidType(type) ? new(type) : throw new ArgumentException("Invalid NeuronTarget type.", nameof(type));

    public bool Matches(NeuronId id)
        => !id.IsEmpty
            && (Type is null || string.Equals(Type, id.Type, StringComparison.Ordinal))
            && (Key is null || string.Equals(Key, id.Key, StringComparison.Ordinal));

    public static implicit operator NeuronTarget(NeuronId id)
        => id.IsEmpty ? throw new ArgumentException("NeuronId cannot be empty.", nameof(id)) : new(id.Type, id.Key);
}
