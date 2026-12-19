using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.Flutter.Compute;

namespace IntoChat.OS.Modules.Flutter;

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
