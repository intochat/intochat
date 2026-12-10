using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Flutter.Compute;

internal sealed record ComputeLedgerState(
    ComputeRow[] Rows,
    long MonthlyBudgetMicros = 0,
    bool BudgetIsExplicit = false)
{
    public ComputeLedgerState() : this([], 0, false) { }

    // Brains that stored the pre-option default never chose it: it reads as "inherit the deployment cap".
    public long ExplicitBudgetMicros => BudgetIsExplicit
        ? MonthlyBudgetMicros
        : MonthlyBudgetMicros == ComputeState.DefaultMonthlyBudgetMicros ? 0 : MonthlyBudgetMicros;
}

[Neuron("ui.compute")]
internal sealed class ComputeNeuron(IOptions<FlutterModuleOptions>? options = null) : DigitalBrain.Neurons.Neuron<ComputeLedgerState>, ICompute
{
    private ComputeQuotaLedger? _ledger;

    private long ConfiguredBudget => (options?.Value.Compute ?? ComputeOptions.Default).MonthlyBudgetMicros;

    private long EffectiveBudget => ComputeLimits.Resolve(State.ExplicitBudgetMicros, ConfiguredBudget);

    private ComputeQuotaLedger Ledger => _ledger ??= new ComputeQuotaLedger(State.Rows ?? [], EffectiveBudget);

    public Task<ComputeState> Read()
    {
        EnsureAuthorized();
        return Task.FromResult(CurrentState(Ledger.ToRows(), EffectiveBudget));
    }

    public async Task<ComputeState> Record(string key, long micros)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentOutOfRangeException.ThrowIfNegative(micros);
        EnsureAuthorized();

        Ledger.Record(key, micros);
        var ordered = Ledger.ToRows();
        var state = CurrentState(ordered, EffectiveBudget);
        // Persist the brain's own choice, never the resolved deployment value as if the brain chose it.
        var explicitBudget = State.ExplicitBudgetMicros;
        var next = new ComputeLedgerState(ordered, explicitBudget, explicitBudget > 0);
        await Save(next, new ComputeChanged(state.SpentMicros));
        return state;
    }

    public async Task<ComputeState> SetBudget(long monthlyBudgetMicros)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(monthlyBudgetMicros);
        EnsureAuthorized();

        var budget = ComputeLimits.Resolve(monthlyBudgetMicros, ConfiguredBudget);
        Ledger.MonthlyBudgetMicros = budget;
        var rows = Ledger.ToRows();
        var state = CurrentState(rows, budget);
        var next = new ComputeLedgerState(rows, monthlyBudgetMicros, monthlyBudgetMicros > 0);
        await Save(next, new ComputeChanged(state.SpentMicros));
        return state;
    }

    private ComputeState CurrentState(ComputeRow[] rows, long monthlyBudgetMicros)
    {
        var active = rows ?? [];
        var spent = active.Sum(static row => row.Micros);
        return new ComputeState(spent, Context.Time.GetUtcNow().AddDays(-30), active, monthlyBudgetMicros);
    }

    private void EnsureAuthorized()
    {
        if (Context.Caller is not { } caller || Id.FullKey() != caller.Brain.Value + "/compute")
        {
            throw new UnauthorizedAccessException("Read usage only through the current brain's compute neuron.");
        }
    }
}
