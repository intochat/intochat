namespace DigitalBrain.Access;

public enum AccessDenial
{
    None = 0,

    UnknownActor = 1,

    OutsideBrain = 2,

    InternalOnly = 3
}

public readonly record struct AccessDecision(bool Allowed, AccessDenial Denial, string? Explanation)
{
    public static readonly AccessDecision Allow = new(true, AccessDenial.None, null);

    public static AccessDecision Deny(AccessDenial denial, string explanation) => new(false, denial, explanation);
}
