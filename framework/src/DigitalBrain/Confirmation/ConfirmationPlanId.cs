namespace DigitalBrain.Confirmation;

/// <summary>The one shape a <see cref="ConfirmationPlan.Id"/> may take, shared by every surface that accepts a plan id.</summary>
public static class ConfirmationPlanId
{
    /// <summary>The longest plan id a surface accepts, in characters.</summary>
    public const int MaxLength = 128;

    /// <summary>True when <paramref name="value"/> is the non-empty, non-whitespace plan id of at most <see cref="MaxLength"/> characters.</summary>
    public static bool IsWellFormed(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= MaxLength;
}
