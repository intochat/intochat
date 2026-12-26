using Orleans.Concurrency;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.UI.Host.Protocol.Compute;

[NeuronAlias("compute"), DefaultNeuronType("ui.compute")]
public interface ICompute
{
    [ReadOnly] Task<ComputeState> Read();
    Task<ComputeState> Record(string key, long micros);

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

public static class ComputeLimits
{
    public const long MinMonthlyBudgetMicros = 1_000_000L;
    public const long MaxMonthlyBudgetMicros = 10_000_000_000L;

    public const long DefaultMonthlyBudgetMicros = 50_000_000L;

    public static long Resolve(long persistedMicros, long configuredMicros)
        => persistedMicros > 0 ? persistedMicros : configuredMicros > 0 ? configuredMicros : 0;

    public static bool Exceeds(long spentMicros, long budgetMicros)
        => budgetMicros > 0 && spentMicros > budgetMicros;
}

[IntoChat.Signal("ui.compute.changed")]
public sealed record ComputeChanged(long SpentMicros) : DigitalBrain.Signal;
