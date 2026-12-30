using IntoChat.Contracts;
using IntoChat.Sdk.AI.Compute;
using Orleans.Concurrency;

namespace IntoChat.Software.UI.Contracts;

[NeuronAlias("compute"), DefaultNeuronType("ui.compute")]
public interface ICompute
{
    [ReadOnly] Task<ComputeState> Read();
    Task<ComputeState> Record(string key, long micros);
    Task<ComputeState> SetBudget(long monthlyBudgetMicros);
}

[GenerateSerializer]
public sealed record ComputeState(
    [property: Id(0)] long SpentMicros,
    [property: Id(1)] DateTimeOffset Since,
    [property: Id(2)] ComputeRow[] Rows,
    [property: Id(3)] long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros,
    [property: Id(4)] ComputeQuotaNotice? CloudQuota = null)
{
    public const long DefaultMonthlyBudgetMicros = ComputeLimits.DefaultMonthlyBudgetMicros;

    public bool BudgetExceeded => ComputeLimits.Exceeds(SpentMicros, MonthlyBudgetMicros);

    public double UtilizationRatio => ComputeLimits.Utilization(SpentMicros, MonthlyBudgetMicros);

    public bool SoftWarningReached => ComputeLimits.IsApproaching(SpentMicros, MonthlyBudgetMicros);

    public DateTimeOffset? PeriodResetAt => Since != default
        ? new DateTimeOffset(Since.UtcDateTime.Year, Since.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1)
        : null;
}

[GenerateSerializer]
public sealed record ComputeRow(
    [property: Id(0)] string Key,
    [property: Id(1)] long Micros,
    [property: Id(2)] long Count);

internal static class ComputeLimits
{
    public const long MinMonthlyBudgetMicros = 1_000_000L;
    public const long MaxMonthlyBudgetMicros = 10_000_000_000L;
    public const long DefaultMonthlyBudgetMicros = 50_000_000L;
    public const double SoftWarningRatio = 0.80d;

    public static long Resolve(long persistedMicros, long configuredMicros)
        => persistedMicros > 0 ? persistedMicros : configuredMicros > 0 ? configuredMicros : 0;

    public static double Utilization(long spentMicros, long budgetMicros)
        => budgetMicros > 0 ? Math.Max(0d, (double)spentMicros / budgetMicros) : 0d;

    public static bool IsApproaching(long spentMicros, long budgetMicros)
        => budgetMicros > 0 && Utilization(spentMicros, budgetMicros) >= SoftWarningRatio;

    public static bool Exceeds(long spentMicros, long budgetMicros)
        => budgetMicros > 0 && spentMicros > budgetMicros;
}

[Signal("ui.compute.changed")]
public sealed record ComputeChanged(long SpentMicros) : Signal;
