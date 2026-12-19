namespace DigitalBrain.Capabilities.Storage.Confinement;

public enum ConfinementReason
{
    Empty,
    Control,
    Unc,
    Device,
    Ads,
    Name,
    HardDeny,
    Outside,
    LinkEscape,
    TooLong,
}

public sealed class ConfinementDenied : UnauthorizedAccessException
{
    public const string FixedMessage = "That location is not available.";

    public ConfinementDenied(ConfinementReason reason)
        : base(FixedMessage)
    {
        Reason = reason;
    }

    public ConfinementReason Reason { get; }
}
