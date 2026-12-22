using IntoChat.Modules.Options;
using IntoChat.Modules.Flutter.Compute;

namespace IntoChat.Modules.Flutter;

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
