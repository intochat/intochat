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

    [ActivatorUtilitiesConstructor]
    public UsageApp(ILogger<UsageApp> logger) => _logger = logger;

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
        var spendTone = state.BudgetExceeded ? "error" : "accent";
        var totalCalls = rows.Sum(static r => r.Count);
        var localRows = rows.Where(static r =>
            r.Key.Contains("local", StringComparison.OrdinalIgnoreCase)
            || r.Key.Contains("ollama", StringComparison.OrdinalIgnoreCase)
            || r.Key.Contains("onnx", StringComparison.OrdinalIgnoreCase)
            || r.Key.Contains("skill", StringComparison.OrdinalIgnoreCase)).ToArray();
        var localCalls = localRows.Sum(static r => r.Count);
        var localRatio = totalCalls > 0 ? (double)localCalls / totalCalls : 0d;
        var localRatioLabel = totalCalls > 0 ? $"{localRatio:P0}" : "Standby";
        var budgetRatio = capped && state.MonthlyBudgetMicros > 0
            ? Math.Clamp((double)state.SpentMicros / state.MonthlyBudgetMicros, 0d, 1d)
            : 0d;

        return VStack(Space.Md)[
            AdaptiveToolbar(
                "Usage",
                subtitle: $"Amounts in USD · 1,000,000 micro-credits = $1.00 · Monthly Cap: {budgetUsd}",
                actions:
                [
                    StatusPill(state.BudgetExceeded ? StatusKind.Error : StatusKind.Done, state.BudgetExceeded ? "Over Cap" : capped ? "Within Cap" : "Uncapped"),
                    PrimaryButton("Refresh usage", Icons.RefreshCw).Key("refresh-usage").Small().Sends(new UsageRefresh()).ToNode(),
                ],
                maxVisibleActions: 2,
                automationName: "Usage actions"),
            Grid(3, Space.Sm)[
                MetricTile(
                    "kpi-usage-usd",
                    "usage",
                    "30-Day Spend",
                    state.FormattedUsd,
                    delta: $"{state.SpentMicros:N0} µ-credits",
                    deltaTone: spendTone,
                    statusLabel: $"Cap {budgetUsd}",
                    statusTone: state.BudgetExceeded ? "error" : "done"),
                MetricTile(
                    "kpi-usage-local-ratio",
                    "usage",
                    "<1ms Local Routing",
                    localRatioLabel,
                    delta: $"{rows.Length} surface(s)",
                    deltaTone: localRatio >= 0.5 ? "done" : "neutral",
                    statusLabel: localCalls > 0 ? $"{localCalls} local call(s)" : "Cloud / standby",
                    statusTone: localCalls > 0 ? "done" : "neutral"),
                MetricTile(
                    "kpi-usage-calls",
                    "usage",
                    "Recorded Calls",
                    $"{totalCalls}",
                    delta: "Last 30 Days",
                    deltaTone: "neutral",
                    statusLabel: state.BudgetExceeded ? "Cap reached" : "Active",
                    statusTone: state.BudgetExceeded ? "error" : "done")
            ],
            Card("Monthly Spend Cap", state.Status)[
                VStack(Space.Sm)[
                    capped
                        ? new Progress("Monthly budget utilization", budgetRatio, $"{state.FormattedUsd} / {budgetUsd}", ShowError: state.BudgetExceeded)
                        : null,
                    OverflowSafeActionRow(
                    [
                        Button("Cap $10", "gauge").Key("cap-10").Small().Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros == 10_000_000L)).Sends(new UsageSetBudget(10_000_000L)).ToNode(),
                        Button("Cap $50", "gauge").Key("cap-50").Small().Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros == 50_000_000L)).Sends(new UsageSetBudget(50_000_000L)).ToNode(),
                        Button("Cap $200", "gauge").Key("cap-200").Small().Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros == 200_000_000L)).Sends(new UsageSetBudget(200_000_000L)).ToNode(),
                        Button("Inherit deployment cap", "gauge").Key("cap-inherit").Small().Style(OsMixStyles.FilterPill(state.MonthlyBudgetMicros <= 0)).Sends(new UsageSetBudget(0L)).ToNode(),
                    ], maxVisible: 4, automationName: "Monthly budget cap presets")
                ]
            ],
            rows.Length > 0
                ? BarChart("Spend by Surface (USD)", [.. rows.Select(static r => (r.Key, Math.Round(r.Micros / 1_000_000d, 2)))], seriesName: "Spend", prefix: "$") with { From = "Compute" }
                : VStack(Space.Sm)[
                    Lottie(MotionAssets.EmptyBrain, width: 44, height: 44, fallbackIcon: Icons.Sparkles, automationName: "No usage recorded"),
                    Empty("No compute recorded yet", "Model requests and local skill runs appear here as they are metered.")
                ],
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
