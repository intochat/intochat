using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.Flutter.Compute;

namespace IntoChat.OS.Modules.Flutter;

/// <summary>
/// The deployment-wide 30-day compute cap for every brain that has not set its own.
/// Micro-credits: 1,000,000 = $1.00. Zero means uncapped.
/// </summary>
public sealed record ComputeOptions
{
    public static ComputeOptions Default { get; } = new();

    [Setting] public long MonthlyBudgetMicros { get; set; } = ComputeLimits.DefaultMonthlyBudgetMicros;

    public void Validate()
    {
        if (MonthlyBudgetMicros < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MonthlyBudgetMicros), "Monthly compute budget cannot be negative.");
        }
    }
}
