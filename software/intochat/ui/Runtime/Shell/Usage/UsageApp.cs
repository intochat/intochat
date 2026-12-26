using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI.Rules;
using System.Globalization;
using System.Text.Json.Serialization;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Sdk.UI.Host.Protocol.Compute;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.UI.Runtime.Shell.Usage;

[Signal("usage.open")]
public sealed partial record UsageOpen : Signal;

[Signal("usage.refresh")]
public sealed partial record UsageRefresh : Signal;

[Signal("usage.set-budget")]
public sealed partial record UsageSetBudget(long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros) : Signal;

[GenerateSerializer, Alias("app.usage.state")]
public sealed partial record UsageAppState(
    [property: Id(0)] long SpentMicros,
    [property: Id(1)] string FormattedUsd,
    [property: Id(2)] string Status,
    [property: Id(3)] ComputeRow[] Rows,
    [property: Id(4)] long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros,
    [property: Id(5)] bool BudgetExceeded = false)
{
    public UsageAppState() : this(0, "$0.00", "No compute recorded.", [], ComputeState.DefaultMonthlyBudgetMicros, false) { }

    [JsonIgnore]
    public bool NonNegativeSpend => SpentMicros >= 0;

    [JsonIgnore]
    public bool NonNegativeMonthlyCap => MonthlyBudgetMicros >= 0;

    [JsonIgnore]
    public bool ConsistentBudgetFlag => BudgetExceeded == ComputeLimits.Exceeds(SpentMicros, MonthlyBudgetMicros);

    public Rule ValidBudgetCap(long budgetMicros) =>
        Decision.Rule("non_positive_budget", budgetMicros, static b => b < 0, "Monthly compute cap cannot be negative.");

    public Decision<UsageAppState> ApplyBudgetCap(long monthlyBudgetMicros)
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

    public UsageAppState ApplySnapshot(ComputeState compute, string status)
    {
        var spent = Math.Max(0L, compute.SpentMicros);
        return new(spent, UsageApp.FormatUsd(spent), status, compute.Rows ?? [], compute.MonthlyBudgetMicros, compute.BudgetExceeded);
    }
}


[GrainType("app.usage"), Screen("app.usage", Title = "Usage", Icon = "wallet", Category = "System")]
internal sealed partial class UsageApp : WorkbenchScreenBase<UsageAppState>
{
    private readonly ILogger _logger;

    [ActivatorUtilitiesConstructor]
    public UsageApp(
        [PersistentState("app-usage", "brain-state")] IPersistentState<UsageAppState> state,
        ILogger<UsageApp> logger)
        : base(state)
        => _logger = logger;

    internal UsageApp(ILogger<UsageApp> logger)
        : this(new InMemoryPersistentState<UsageAppState>(), logger)
    {
    }

    private ICompute? Compute => this.HasContract("ui.compute") ? Brain.Get<ICompute>("compute") : null;

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<UsageApp>(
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
        if (State.ValidBudgetCap(cap).Broken || Compute is not { } computeSlot)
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
        catch (Exception ex) when (ex is not OperationCanceledException)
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
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_Failed_to_read_compute_state_falling(_logger, ex);
            var usd = FormatUsd(State.SpentMicros);
            await Show(State with { FormattedUsd = usd, Status = $"{statusPrefix} Total: {usd}." });
        }
    }

    public static string FormatUsd(long micros) => string.Create(CultureInfo.InvariantCulture, $"${micros / 1_000_000m:0.00}");

    protected override Node RenderNode(UsageAppState state)
    {
        var rows = state.Rows ?? [];
        var capped = state.MonthlyBudgetMicros > 0;
        var budgetUsd = capped ? FormatUsd(state.MonthlyBudgetMicros) : "Uncapped";
        return VStack(
            Space.Md,
            RenderToolbar(state, capped, budgetUsd),
            RenderKpiGrid(state, rows, budgetUsd),
            RenderCapCard(state, capped, budgetUsd),
            rows.Length > 0
                ? new Chart("bar", "Spend by Surface (USD)", [.. rows.Select(static r => new ChartPointNode(r.Key, Math.Round(r.Micros / 1_000_000d, 2)))], SeriesName: "Spend", From: "Compute", Prefix: "$")
                : VStack(
                    Space.Sm,
                    new LottieNode(MotionAssets.EmptyBrain, Width: 44, Height: 44, FallbackIcon: Icons.Sparkles, AutomationName: "No usage recorded"),
                    new EmptyStateNode("No compute recorded yet", "Model requests and local skill runs appear here as they are metered.")),
            new DataTable(
                "Metered Compute by Surface",
                ["Surface", "Calls", "Micro-Credits", "USD"],
                [.. rows.Select(r => (IReadOnlyList<string>)[r.Key, r.Count.ToString(CultureInfo.InvariantCulture), r.Micros.ToString("N0", CultureInfo.InvariantCulture), FormatUsd(r.Micros)])]));
    }

    private static Node RenderToolbar(UsageAppState state, bool capped, string budgetUsd) => HStack(
        Space.Sm,
        new Heading("Usage", 2, $"Amounts in USD · 1,000,000 micro-credits = $1.00 · Monthly Cap: {budgetUsd}"),
        new Spacer(0),
        new ActionRowNode(
        [
            StatusPill(state.BudgetExceeded ? StatusKind.Error : StatusKind.Done, state.BudgetExceeded ? "Over Cap" : capped ? "Within Cap" : "Uncapped"),
            Kit.Button("Refresh usage", new UsageRefresh(), ButtonVariant.Primary, Icons.RefreshCw, "refresh-usage", small: true),
        ], MaxVisible: 2, AutomationName: "Usage actions"));

    private static Node RenderKpiGrid(UsageAppState state, ComputeRow[] rows, string budgetUsd)
    {
        var totalCalls = rows.Sum(static r => r.Count);
        var localCalls = rows.Where(static r => r.Key.Contains("local", StringComparison.OrdinalIgnoreCase)
            || r.Key.Contains("ollama", StringComparison.OrdinalIgnoreCase)
            || r.Key.Contains("onnx", StringComparison.OrdinalIgnoreCase)
            || r.Key.Contains("skill", StringComparison.OrdinalIgnoreCase)).Sum(static r => r.Count);
        var localRatio = totalCalls > 0 ? (double)localCalls / totalCalls : 0d;
        return Grid(
            3,
            Space.Sm,
            new MetricTileNode("kpi-usage-usd", "usage", "30-Day Spend", state.FormattedUsd, Delta: $"{state.SpentMicros:N0} µ-credits", DeltaTone: state.BudgetExceeded ? "error" : "accent", StatusLabel: $"Cap {budgetUsd}", StatusTone: state.BudgetExceeded ? "error" : "done"),
            new MetricTileNode("kpi-usage-local-ratio", "usage", "<1ms Local Routing", totalCalls > 0 ? $"{localRatio:P0}" : "Standby", Delta: $"{rows.Length} surface(s)", DeltaTone: localRatio >= 0.5 ? "done" : "neutral", StatusLabel: localCalls > 0 ? $"{localCalls} local call(s)" : "Cloud / standby", StatusTone: localCalls > 0 ? "done" : "neutral"),
            new MetricTileNode("kpi-usage-calls", "usage", "Recorded Calls", $"{totalCalls}", Delta: "Last 30 Days", DeltaTone: "neutral", StatusLabel: state.BudgetExceeded ? "Cap reached" : "Active", StatusTone: state.BudgetExceeded ? "error" : "done"));
    }

    private static Node RenderCapCard(UsageAppState state, bool capped, string budgetUsd)
    {
        var budgetRatio = capped && state.MonthlyBudgetMicros > 0 ? Math.Clamp((double)state.SpentMicros / state.MonthlyBudgetMicros, 0d, 1d) : 0d;
        return new Card("Monthly Spend Cap", state.Status,
        [
            VStack(
                Space.Sm,
                capped ? new Progress("Monthly budget utilization", budgetRatio, $"{state.FormattedUsd} / {budgetUsd}", ShowError: state.BudgetExceeded) : null,
                new ActionRowNode(
                [
                    Kit.Button("Cap $10", new UsageSetBudget(10_000_000L), icon: "gauge", key: "cap-10", small: true),
                    Kit.Button("Cap $50", new UsageSetBudget(50_000_000L), icon: "gauge", key: "cap-50", small: true),
                    Kit.Button("Cap $200", new UsageSetBudget(200_000_000L), icon: "gauge", key: "cap-200", small: true),
                    Kit.Button("Inherit deployment cap", new UsageSetBudget(0L), icon: "gauge", key: "cap-inherit", small: true),
                ], MaxVisible: 4, AutomationName: "Monthly budget cap presets"))
        ]);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to set compute budget; falling back to local state.")]
    private static partial void Warn_Failed_to_set_compute_budget_falling(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read compute state; falling back to local state.")]
    private static partial void Warn_Failed_to_read_compute_state_falling(ILogger logger, Exception exception);
}