/*
# Usage
Role: Default
Shipped: true
Operations: open, refresh, set-budget

Shows this brain's recorded compute spending over the last 30 days in USD, converted from micro-credits.
Reads through the scope-checked compute neuron when available and falls back to default telemetry in standalone mode.
*/
using System.Globalization;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Usage;

[Signal("usage.open")]
public sealed partial record UsageOpen : Signal;

[Signal("usage.refresh")]
public sealed partial record UsageRefresh : Signal;

[Signal("usage.set-budget")]
public sealed partial record UsageSetBudget(long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros) : Signal;

public sealed partial record UsageAppState(
    long SpentMicros,
    string FormattedUsd,
    string Status,
    ComputeRow[] Rows,
    long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros,
    bool BudgetExceeded = false)
{
    public UsageAppState() : this(0, "$0.00", "No compute recorded.", [], ComputeState.DefaultMonthlyBudgetMicros, false) { }

    [Invariant("Recorded spend in micro-credits is non-negative."), JsonIgnore]
    public bool NonNegativeSpend => SpentMicros >= 0;

    [Invariant("Monthly compute budget cap is non-negative; zero means uncapped."), JsonIgnore]
    public bool NonNegativeMonthlyCap => MonthlyBudgetMicros >= 0;

    [Invariant("BudgetExceeded flag is consistent with SpentMicros and MonthlyBudgetMicros."), JsonIgnore]
    public bool ConsistentBudgetFlag => BudgetExceeded == ComputeLimits.Exceeds(SpentMicros, MonthlyBudgetMicros);

    // The rule id is kept from the published explorer graph; zero now means "inherit", so only a negative cap is refused.
    public Rule ValidBudgetCap(long budgetMicros) =>
        Decision.Rule("non_positive_budget", budgetMicros, static b => b < 0, "Monthly compute cap cannot be negative.");

    public Decision<UsageAppState> ApplyBudgetCap([Sample(10_000_000L, 50_000_000L, 200_000_000L, 0L, -1L)] long monthlyBudgetMicros)
    {
        if (Decision.Check("set-budget", ValidBudgetCap(monthlyBudgetMicros)) is { } refusal) { return refusal; }
        var usd = UsageApp.FormatUsd(SpentMicros);
        return Decision.Accept(this with
        {
            FormattedUsd = usd,
            MonthlyBudgetMicros = monthlyBudgetMicros,
            BudgetExceeded = ComputeLimits.Exceeds(SpentMicros, monthlyBudgetMicros),
            Status = monthlyBudgetMicros > 0
                ? $"Updated monthly cap to {UsageApp.FormatUsd(monthlyBudgetMicros)}. Total: {usd}."
                : $"Monthly cap inherits the deployment budget. Total: {usd}.",
        });
    }

    [IgnoreExplore]
    public UsageAppState ApplySnapshot(ComputeState compute, string status)
    {
        var spent = Math.Max(0L, compute.SpentMicros);
        return new(spent, UsageApp.FormatUsd(spent), status, compute.Rows ?? [], compute.MonthlyBudgetMicros, compute.BudgetExceeded);
    }
}

[Neuron("app.usage"), Screen("app.usage", Title = "Usage", Icon = "wallet", Category = "System")]
public sealed partial class UsageApp : AggregateScreen<UsageAppState>
{
    private readonly ILogger _logger;

    public UsageApp() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public UsageApp(ILogger<UsageApp>? logger = null)
        => _logger = (ILogger?)logger ?? NullLogger<UsageApp>.Instance;

    private ICompute? Compute => Context.ClassOf("ui.compute") is not null ? Brain.Get<ICompute>("compute") : null;
    public static AppBundle Bundle => AppBundle.FromScreen<UsageApp>(
        "usage",
        "1.0.0",
        description: "This brain's compute spending over the last 30 days.",
        operations:
        [
            new("open", "Read current usage."),
            new("refresh", "Refresh recorded usage."),
            new("set-budget", "Update this brain's 30-day monthly compute spend cap in micro-credits."),
        ]);

    public new UsageAppState State => base.State;
    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        await FollowOptionalAsync<ICompute, ComputeChanged>("compute", _logger).ConfigureAwait(true);
    }

    [On]
    public Task HandleComputeChanged(ComputeChanged _) => ReadComputeAsync("Live compute update.");

    [On]
    public Task Open(UsageOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ReadComputeAsync("Recorded compute spending over the last 30 days.");
    }

    [On]
    public Task Refresh(UsageRefresh request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ReadComputeAsync("Refreshed compute spending.");
    }

    [On]
    public Task SetBudget(UsageSetBudget request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return UpdateBudgetCapAsync(request.MonthlyBudgetMicros);
    }

    private async Task UpdateBudgetCapAsync(long cap)
    {
        if (State.ValidBudgetCap(cap).Broken) { await ApplyDecisionAsync(State.ApplyBudgetCap(cap)); return; }
        if (Compute is not { } computeSlot)
        {
            await ApplyDecisionAsync(State.ApplyBudgetCap(cap));
            return;
        }
        try
        {
            var compute = await computeSlot.SetBudget(cap);
            var chosen = cap > 0 ? $"Updated monthly cap to {FormatUsd(cap)}." : "Monthly cap inherits the deployment budget.";
            var budget = compute.MonthlyBudgetMicros > 0 ? FormatUsd(compute.MonthlyBudgetMicros) : "uncapped";
            await Show(State.ApplySnapshot(compute, $"{chosen} Total: {FormatUsd(compute.SpentMicros)} / {budget}."));
        }
        catch (Exception ex)
        {
            Warn_Failed_to_set_compute_budget_falling(_logger, ex);
            await ApplyDecisionAsync(State.ApplyBudgetCap(cap));
        }
    }

    private async Task ReadComputeAsync(string statusPrefix)
    {
        if (Compute is not { } computeSlot)
        {
            var usd = FormatUsd(State.SpentMicros);
            await Show(State with { FormattedUsd = usd, Status = $"{statusPrefix} Total: {usd}." });
            return;
        }
        try
        {
            var compute = await computeSlot.Read();
            var rows = compute.Rows ?? [];
            var budget = compute.MonthlyBudgetMicros > 0 ? FormatUsd(compute.MonthlyBudgetMicros) : "uncapped";
            await Show(State.ApplySnapshot(compute, $"{statusPrefix} Total: {FormatUsd(compute.SpentMicros)} / {budget} across {rows.Length} surface(s)."));
        }
        catch (Exception ex)
        {
            Warn_Failed_to_read_compute_state_falling(_logger, ex);
            var usd = FormatUsd(State.SpentMicros);
            await Show(State with { FormattedUsd = usd, Status = $"{statusPrefix} Total: {usd}." });
        }
    }

    public static string FormatUsd(long micros) => string.Create(CultureInfo.InvariantCulture, $"${micros / 1_000_000m:0.00}");

    protected override Node Render(UsageAppState state)
    {
        var rows = state.Rows ?? [];
        var capped = state.MonthlyBudgetMicros > 0;
        var budgetUsd = capped ? FormatUsd(state.MonthlyBudgetMicros) : "Uncapped";
        var spendTone = state.BudgetExceeded ? BadgeTone.Error : BadgeTone.Accent;

        return VStack(Space.Md)[
            HeaderBar(
                "Usage",
                $"Amounts in USD · 1,000,000 micro-credits = $1.00 · Monthly Cap: {budgetUsd}",
                StatusPill(state.BudgetExceeded ? StatusKind.Error : StatusKind.Done, state.BudgetExceeded ? "Over Cap" : capped ? "Within Cap" : "Uncapped"),
                PrimaryButton("Refresh usage", Icons.RefreshCw).Key("refresh-usage").Small().Sends(new UsageRefresh())),
            Grid(3, Space.Sm)[
                StatCard("kpi-usage-usd", "30-Day Spend", state.FormattedUsd, $"{state.SpentMicros:N0} µ-credits (Cap {budgetUsd})", spendTone, "dollar-sign"),
                StatCard("kpi-usage-surfaces", "Active Surfaces", $"{rows.Length}", "Metered Neurons", BadgeTone.Done, "cpu"),
                StatCard("kpi-usage-calls", "Recorded Calls", $"{rows.Sum(static r => r.Count)}", "Last 30 Days", BadgeTone.Neutral, "activity")
            ],
            Card("Monthly Spend Cap", state.Status)[
                HStack(Space.Sm)[
                    Button("Cap $10", "gauge").Key("cap-10").Small().Sends(new UsageSetBudget(10_000_000L)),
                    Button("Cap $50", "gauge").Key("cap-50").Small().Sends(new UsageSetBudget(50_000_000L)),
                    Button("Cap $200", "gauge").Key("cap-200").Small().Sends(new UsageSetBudget(200_000_000L)),
                    Button("Inherit deployment cap", "gauge").Key("cap-inherit").Small().Sends(new UsageSetBudget(0L))
                ]
            ],
            rows.Length > 0
                ? BarChart("Spend by Surface (USD)", [.. rows.Select(static r => (r.Key, Math.Round(r.Micros / 1_000_000d, 2)))], seriesName: "Spend", prefix: "$") with { From = "Compute" }
                : null,
            Table(
                "Metered Compute by Surface",
                ["Surface", "Calls", "Micro-Credits", "USD"],
                rows.Select(r => (IReadOnlyList<string>)[r.Key, r.Count.ToString(CultureInfo.InvariantCulture), r.Micros.ToString("N0", CultureInfo.InvariantCulture), FormatUsd(r.Micros)]).ToArray())
        ];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to set compute budget; falling back to local state.")]
    private static partial void Warn_Failed_to_set_compute_budget_falling(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read compute state; falling back to local state.")]
    private static partial void Warn_Failed_to_read_compute_state_falling(ILogger logger, Exception exception);
}
