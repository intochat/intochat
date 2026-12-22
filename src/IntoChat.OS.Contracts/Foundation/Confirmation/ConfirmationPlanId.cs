namespace DigitalBrain.Confirmation;

public static class ConfirmationPlanId
{
    public const int MaxLength = 128;

    public static bool IsWellFormed(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= MaxLength;
}
