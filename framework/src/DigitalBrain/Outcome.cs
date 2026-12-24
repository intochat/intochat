using Orleans;

namespace DigitalBrain;

[GenerateSerializer, Immutable]
public readonly record struct Outcome
{
    public Outcome(float valence)
    {
        if (!float.IsFinite(valence) || valence < -1f || valence > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(valence));
        }

        Valence = valence;
    }

    [Id(0)]
    public float Valence { get; }

    public static Outcome Success => new(1f);

    public static Outcome Failure => new(-1f);

    public static Outcome Neutral => new(0f);

    public static Outcome FromValence(float valence) => new(valence);
}
