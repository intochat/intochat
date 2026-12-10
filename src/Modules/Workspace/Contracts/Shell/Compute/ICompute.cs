using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Flutter.Compute;

[NeuronAlias("compute"), DefaultNeuronType("ui.compute")]
public interface ICompute
{
    [DigitalBrain.Contracts.ReadOnlyCall] Task<ComputeState> Read();
    Task<ComputeState> Record(string key, long micros);

    // Zero clears this brain's explicit cap, so it inherits the deployment option.
    Task<ComputeState> SetBudget(long monthlyBudgetMicros);
}

public sealed record ComputeState(
    long SpentMicros,
    DateTimeOffset Since,
    ComputeRow[] Rows,
    long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros)
{
    public const long DefaultMonthlyBudgetMicros = ComputeLimits.DefaultMonthlyBudgetMicros;

    public bool BudgetExceeded => ComputeLimits.Exceeds(SpentMicros, MonthlyBudgetMicros);
}

public sealed record ComputeRow(
    string Key,
    long Micros,
    long Count);

// The bounds, the default and the resolution shared by the deployment cap, the brain cap and their UI.
public static class ComputeLimits
{
    public const long MinMonthlyBudgetMicros = 1_000_000L;       // $1.00
    public const long MaxMonthlyBudgetMicros = 10_000_000_000L;  // $10,000.00

    // The cap brains had before the deployment option existed, so no brain loses protection on upgrade.
    public const long DefaultMonthlyBudgetMicros = 50_000_000L;  // $50.00

    // The brain's explicit cap wins; otherwise the deployment option; otherwise no cap at all.
    public static long Resolve(long persistedMicros, long configuredMicros)
        => persistedMicros > 0 ? persistedMicros : configuredMicros > 0 ? configuredMicros : 0;

    // A zero cap is uncapped, so it is never exceeded.
    public static bool Exceeds(long spentMicros, long budgetMicros)
        => budgetMicros > 0 && spentMicros > budgetMicros;
}

[DigitalBrain.Signal("ui.compute.changed")]
public sealed record ComputeChanged(long SpentMicros) : DigitalBrain.Signal;
