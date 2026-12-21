using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$target")]
[JsonDerivedType(typeof(Any), "any")]
[JsonDerivedType(typeof(Exact), "exact")]
[JsonDerivedType(typeof(ByType), "type")]
[JsonDerivedType(typeof(Near), "near")]
public abstract record NeuronTarget
{
    private protected NeuronTarget()
    {
    }

    public static NeuronTarget All { get; } = new Any();

    public static NeuronTarget Of(NeuronId id) => new Exact(id.Type, id.Key);

    public static NeuronTarget OfAddress(string type, string key) => new Exact(type, key);

    public static NeuronTarget OfType(string type) => new ByType(type);

    public static NeuronTarget SimilarTo(Embedding meaning, float minSimilarity) => new Near(meaning, minSimilarity);

    public abstract bool Matches(NeuronId id, Embedding? meaning = null);

    public sealed record Any : NeuronTarget
    {
        public override bool Matches(NeuronId id, Embedding? meaning = null) => true;
    }

    public sealed record Exact : NeuronTarget
    {
        [JsonConstructor]
        public Exact(string type, string key)
        {
            if (!IdGuard.IsValidNeuronType(type))
            {
                throw new ArgumentException("NeuronTarget type must be 1-128 printable characters without '/'.", nameof(type));
            }

            if (!IdGuard.IsValidNeuronKey(key))
            {
                throw new ArgumentException("NeuronTarget key must be 1-256 printable characters without leading/trailing '/' or '//'.", nameof(key));
            }

            Type = type;
            Key = key;
        }

        public string Type { get; }

        public string Key { get; }

        public override bool Matches(NeuronId id, Embedding? meaning = null)
            => string.Equals(id.Type, Type, StringComparison.Ordinal)
                && string.Equals(id.Key, Key, StringComparison.Ordinal);
    }

    public sealed record ByType : NeuronTarget
    {
        [JsonConstructor]
        public ByType(string type)
        {
            if (!IdGuard.IsValidNeuronType(type))
            {
                throw new ArgumentException("NeuronTarget type must be 1-128 printable characters without '/'.", nameof(type));
            }

            Type = type;
        }

        public string Type { get; }

        public override bool Matches(NeuronId id, Embedding? meaning = null)
            => string.Equals(id.Type, Type, StringComparison.Ordinal);
    }

    public sealed record Near : NeuronTarget
    {
        [JsonConstructor]
        public Near(Embedding meaning, float minSimilarity)
        {
            ArgumentNullException.ThrowIfNull(meaning);
            if (!float.IsFinite(minSimilarity))
            {
                throw new ArgumentOutOfRangeException(nameof(minSimilarity), "MinSimilarity must be finite.");
            }

            Meaning = meaning;
            MinSimilarity = Math.Clamp(minSimilarity, -1f, 1f);
        }

        public Embedding Meaning { get; }

        public float MinSimilarity { get; }

        public override bool Matches(NeuronId id, Embedding? meaning = null)
            => Meaning.Matches(meaning, MinSimilarity);
    }
}
