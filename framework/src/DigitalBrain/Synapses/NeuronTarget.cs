using System.Text.Json.Serialization;

namespace DigitalBrain;

public readonly record struct NeuronTarget
{
    [JsonConstructor]
    public NeuronTarget(string? type, string? key)
    {
        if (type is null)
        {
            if (key is not null)
            {
                throw new ArgumentException("NeuronTarget key requires a non-null type.", nameof(key));
            }

            Type = null;
            Key = null;
            return;
        }

        if (!IdGuard.IsValidNeuronType(type))
        {
            throw new ArgumentException("NeuronTarget type must be 1-128 printable characters without '/'.", nameof(type));
        }

        if (key is not null && !IdGuard.IsValidNeuronKey(key))
        {
            throw new ArgumentException("NeuronTarget key must be 1-256 printable characters without leading/trailing '/' or '//'.", nameof(key));
        }

        Type = type;
        Key = key;
    }

    public string? Type { get; }

    public string? Key { get; }

    public static NeuronTarget All => default;

    public static NeuronTarget Of(NeuronId id)
        => id.IsEmpty
            ? throw new ArgumentException("NeuronTarget requires a valid NeuronId.", nameof(id))
            : new(id.Type, id.Key);

    public static NeuronTarget OfAddress(string type, string key)
        => !IdGuard.IsValidNeuronKey(key)
            ? throw new ArgumentException("NeuronTarget key must be 1-256 printable characters without leading/trailing '/' or '//'.", nameof(key))
            : new(type, key);

    public static NeuronTarget OfType(string type)
        => !IdGuard.IsValidNeuronType(type)
            ? throw new ArgumentException("NeuronTarget type must be 1-128 printable characters without '/'.", nameof(type))
            : new(type, null);

    public bool Matches(NeuronId id)
        => (Type is null || string.Equals(id.Type, Type, StringComparison.Ordinal))
            && (Key is null || string.Equals(id.Key, Key, StringComparison.Ordinal));
}
