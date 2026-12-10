using DigitalBrain.Testing;
using IntoChat.OS.Modules.Flutter.Compute;

namespace IntoChat.OS.Modules.Flutter;

public sealed class FlutterModuleOnTestOS : ModuleOnTestOSFacts<FlutterModule>
{
    [Fact]
    public void ComputeBudgetResolvesTheBrainCapThenTheDeploymentCapThenUncapped()
    {
        Assert.Equal(10_000_000L, ComputeLimits.Resolve(10_000_000L, 50_000_000L));
        Assert.Equal(50_000_000L, ComputeLimits.Resolve(0L, 50_000_000L));
        Assert.Equal(0L, ComputeLimits.Resolve(0L, 0L));
        Assert.Equal(ComputeLimits.DefaultMonthlyBudgetMicros, new ComputeOptions().MonthlyBudgetMicros);
        Assert.Equal(0L, new ComputeOptions { MonthlyBudgetMicros = 0L }.MonthlyBudgetMicros);
    }

    [Fact]
    public void ComputeStateAndLedgerTreatAZeroCapAsUncapped()
    {
        var within = new ComputeState(1_970_000L, DateTimeOffset.UtcNow, [], ComputeLimits.DefaultMonthlyBudgetMicros);
        Assert.False(within.BudgetExceeded);

        var exceeded = new ComputeState(50_000_001L, DateTimeOffset.UtcNow, [], ComputeLimits.DefaultMonthlyBudgetMicros);
        Assert.True(exceeded.BudgetExceeded);

        var uncapped = new ComputeState(long.MaxValue / 2, DateTimeOffset.UtcNow, [], 0L);
        Assert.False(uncapped.BudgetExceeded);
        Assert.False(ComputeQuotaLedger.CheckBudget(long.MaxValue / 2, 0L));

        var ledger = new ComputeQuotaLedger(monthlyBudgetMicros: 0L);
        ledger.Record("ino", 999_999L);
        Assert.False(ledger.IsBudgetExhausted);
        ledger.EnforceQuota();
    }

    [Fact]
    public void LegacyStoredDefaultInheritsWhileAnyOtherStoredCapStaysExplicit()
    {
        Assert.False(new ComputeLedgerState().BudgetIsExplicit);
        Assert.Equal(0L, new ComputeLedgerState([], ComputeState.DefaultMonthlyBudgetMicros, BudgetIsExplicit: false).ExplicitBudgetMicros);
        Assert.Equal(20_000_000L, new ComputeLedgerState([], 20_000_000L, BudgetIsExplicit: false).ExplicitBudgetMicros);
        Assert.Equal(ComputeState.DefaultMonthlyBudgetMicros, new ComputeLedgerState([], ComputeState.DefaultMonthlyBudgetMicros, BudgetIsExplicit: true).ExplicitBudgetMicros);
    }

    [Fact]
    public void FlutterModuleOptionsCarryTheComputeDeploymentOption()
    {
        var options = new FlutterModuleOptions();
        Assert.Equal(ComputeLimits.DefaultMonthlyBudgetMicros, options.Compute.MonthlyBudgetMicros);

        options.Compute = new ComputeOptions { MonthlyBudgetMicros = -1L };
        Assert.Throws<ArgumentOutOfRangeException>(options.Validate);
    }
}
