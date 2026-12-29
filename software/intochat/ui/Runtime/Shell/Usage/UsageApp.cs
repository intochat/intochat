using System.Globalization;
using System.Text.Json.Serialization;
using IntoChat.Rules;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using IntoChat.Software.UI.Contracts;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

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
    [property: Id(5)] bool BudgetExceeded = false,
    [property: Id(6)] DateTimeOffset? PeriodResetAt = null,
    [property: Id(7)] ComputeQuotaNotice? CloudQuota = null)
{
    public UsageAppState() : this(0, "$0.00", "No compute recorded.", [], ComputeState.DefaultMonthlyBudgetMicros, false, null, null) { }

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
        return new(
            spent,
            UsageApp.FormatUsd(spent),
            status,
            compute.Rows ?? [],
            compute.MonthlyBudgetMicros,
            compute.BudgetExceeded,
            compute.PeriodResetAt ?? PeriodResetAt,
            compute.CloudQuota ?? CloudQuota);
    }
}

[GrainType("app.usage"), Screen("app.usage", Title = "Usage", Icon = "wallet", Category = "System")]
internal sealed partial class UsageApp : Screen<UsageAppState>
{
    private readonly ILogger _logger;
    private readonly IComputeQuotaTracker? _quotaTracker;

    [ActivatorUtilitiesConstructor]
    public UsageApp(
        [PersistentState("app-usage", "brain-state")] IPersistentState<UsageAppState> state,
        ILogger<UsageApp> logger,
        IComputeQuotaTracker? quotaTracker = null)
        : base(state)
    {
        _logger = logger;
        _quotaTracker = quotaTracker;
    }

    internal UsageApp(ILogger<UsageApp> logger, IComputeQuotaTracker? quotaTracker = null)
        : this(new InMemoryPersistentState<UsageAppState>(), logger, quotaTracker)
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

    public View Render() => Preview(State);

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
            await Apply(State.ApplyBudgetCap(cap));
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
            WarnFailedToSetBudget(_logger, ex);
            await Apply(State.ApplyBudgetCap(cap));
        }
    }

    private async Task ReadComputeAsync(string statusPrefix)
    {
        var latestQuota = _quotaTracker?.GetLatest(IsAttached ? Id.Brain : null);
        if (Compute is not { } computeSlot)
        {
            var usd = FormatUsd(State.SpentMicros);
            await Show(State with
            {
                FormattedUsd = usd,
                Status = $"{statusPrefix} Total: {usd}.",
                CloudQuota = latestQuota ?? State.CloudQuota,
                PeriodResetAt = latestQuota?.ResetAt ?? State.PeriodResetAt,
            });
            return;
        }

        try
        {
            var compute = await computeSlot.Read();
            var rows = compute.Rows ?? [];
            var budget = compute.MonthlyBudgetMicros > 0 ? FormatUsd(compute.MonthlyBudgetMicros) : "uncapped";
            var next = State.ApplySnapshot(compute, $"{statusPrefix} Total: {FormatUsd(compute.SpentMicros)} / {budget} across {rows.Length} surface(s).");
            if (latestQuota is not null && next.CloudQuota is null)
            {
                next = next with
                {
                    CloudQuota = latestQuota,
                    PeriodResetAt = next.PeriodResetAt ?? latestQuota.ResetAt,
                };
            }
            await Show(next);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnFailedToReadCompute(_logger, ex);
            var usd = FormatUsd(State.SpentMicros);
            await Show(State with
            {
                FormattedUsd = usd,
                Status = $"{statusPrefix} Total: {usd}.",
                CloudQuota = latestQuota ?? State.CloudQuota,
                PeriodResetAt = latestQuota?.ResetAt ?? State.PeriodResetAt,
            });
        }
    }

    public static string FormatUsd(long micros) => string.Create(CultureInfo.InvariantCulture, $"${micros / 1_000_000m:0.00}");

    protected override View Render(UsageAppState state)
    {
        var rows = state.Rows ?? [];
        var capped = state.MonthlyBudgetMicros > 0;
        var budgetUsd = capped ? FormatUsd(state.MonthlyBudgetMicros) : "Uncapped";
        var totalCalls = rows.Sum(static r => r.Count);
        var localUtilization = ComputeLimits.Utilization(state.SpentMicros, state.MonthlyBudgetMicros);
        var approachingCap = !state.BudgetExceeded && ComputeLimits.IsApproaching(state.SpentMicros, state.MonthlyBudgetMicros);
        var cloudQuota = state.CloudQuota;
        var cloudHardStop = cloudQuota?.Severity == ComputeQuotaSeverity.HardStop;
        var cloudSoftWarning = cloudQuota?.Severity == ComputeQuotaSeverity.SoftWarning;
        var effectiveRatio = Math.Max(localUtilization, cloudQuota?.UtilizationRatio ?? 0d);
        var pct = (int)Math.Round(Math.Clamp(effectiveRatio, 0d, 10d) * 100d);
        var resetAt = cloudQuota?.ResetAt ?? state.PeriodResetAt;
        var resetSuffix = resetAt is { } r
            ? $" · Resets {r.ToUniversalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}"
            : string.Empty;

        var statusKind = state.BudgetExceeded || cloudHardStop
            ? StatusKind.Error
            : approachingCap || cloudSoftWarning
                ? StatusKind.NeedsYou
                : StatusKind.Done;

        var statusLabel = state.BudgetExceeded
            ? "Over Cap"
            : cloudHardStop
                ? "Cloud Quota Reached"
                : approachingCap || cloudSoftWarning
                    ? $"Approaching Cap ({pct}%)"
                    : capped
                        ? "Within Cap"
                        : "Uncapped";

        var capSubtitle = (state.BudgetExceeded
            ? "Cap reached"
            : approachingCap
                ? $"Approaching Cap ({pct}%)"
                : "Active") + resetSuffix;

        Node? quotaAlertNode = null;
        if (state.BudgetExceeded || approachingCap || cloudQuota is not null)
        {
            var effectiveNotice = cloudQuota ?? new ComputeQuotaNotice(
                Severity: state.BudgetExceeded ? ComputeQuotaSeverity.HardStop : ComputeQuotaSeverity.SoftWarning,
                Source: ComputeQuotaSource.LocalMonthlyBudget,
                UtilizationRatio: localUtilization,
                ResetAt: resetAt,
                ErrorCode: state.BudgetExceeded ? "monthly_budget_exceeded" : "soft_warning",
                SpentMicros: state.SpentMicros,
                BudgetMicros: state.MonthlyBudgetMicros);

            var suggestedCap = Math.Max(state.MonthlyBudgetMicros > 0 ? state.MonthlyBudgetMicros * 2 : 50_000_000L, 50_000_000L);
            quotaAlertNode = new Panel(
                "panel:usage-quota-alert",
                [
                    Layout.VStack(
                        Space.Sm,
                        new Banner(
                            "banner:usage-quota-alert",
                            ComputeQuotaParser.FormatUserMessage(effectiveNotice),
                            Tone: effectiveNotice.Severity == ComputeQuotaSeverity.HardStop ? UiTone.Danger : UiTone.Warning,
                            Title: ComputeQuotaParser.FormatTitle(effectiveNotice),
                            Icon: "alert-triangle"),
                        Layout.HStack(
                            Space.Xs,
                            new Button("btn:usage-upgrade", "Upgrade plan", Intent: new Intent(IntentKind.OpenSettings, "ai"), Icon: "sparkles", Variant: ButtonVariant.Primary).WithSize(ControlSize.Sm),
                            new Button("btn:usage-byok", "Add BYO key", Intent: new Intent(IntentKind.OpenSettings, "ai"), Icon: "key", Variant: ButtonVariant.Secondary).WithSize(ControlSize.Sm),
                            new Button("btn:usage-raise-cap", $"Raise cap to {FormatUsd(suggestedCap)}", Icon: "sliders", Variant: ButtonVariant.Secondary).Sends(new UsageSetBudget(suggestedCap)).WithSize(ControlSize.Sm))),
                ],
                Surface: "subtle",
                Padding: 12);
        }

        return new View("Usage", Layout.VStack(
            Space.Md,
            Layout.HStack(
                Space.Sm,
                new Heading("Usage", 2, $"30-day metered compute · Monthly Cap: {budgetUsd}{resetSuffix}"),
                new StatusPill(statusKind, statusLabel),
                new Button("refresh-usage", "Refresh usage", Variant: ButtonVariant.Primary, Icon: Icons.RefreshCw).Sends(new UsageRefresh()).WithSize(ControlSize.Sm)),
            quotaAlertNode,
            Layout.Grid(
                3,
                Space.Sm,
                Layout.Panel("kpi-spend", new Heading(state.FormattedUsd, 3, $"{state.SpentMicros:N0} µ-credits"), title: "30-Day Spend"),
                Layout.Panel("kpi-calls", new Heading(totalCalls.ToString(CultureInfo.InvariantCulture), 3, $"{rows.Length} surface(s)"), title: "Recorded Calls"),
                Layout.Panel("kpi-cap", new Heading(budgetUsd, 3, capSubtitle), title: "Monthly Cap")),
            Layout.Panel(
                "panel:budget",
                title: "Monthly Spend Cap",
                subtitle: state.Status,
                child: Layout.HStack(
                    Space.Sm,
                    new Button("cap-10", "Cap $10").Sends(new UsageSetBudget(10_000_000L)).WithSize(ControlSize.Sm),
                    new Button("cap-50", "Cap $50").Sends(new UsageSetBudget(50_000_000L)).WithSize(ControlSize.Sm),
                    new Button("cap-200", "Cap $200").Sends(new UsageSetBudget(200_000_000L)).WithSize(ControlSize.Sm),
                    new Button("cap-inherit", "Inherit deployment cap").Sends(new UsageSetBudget(0L)).WithSize(ControlSize.Sm))),
            rows.Length > 0
                ? new DataTable(
                    "Metered Compute by Surface",
                    ["Surface", "Calls", "Micro-Credits", "USD"],
                    [.. rows.Select(r => (IReadOnlyList<string>)[r.Key, r.Count.ToString(CultureInfo.InvariantCulture), r.Micros.ToString("N0", CultureInfo.InvariantCulture), FormatUsd(r.Micros)])])
                : new EmptyState("No compute recorded yet", "Model requests and local skill runs appear here as they are metered.")));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to set compute budget; falling back to local state.")]
    private static partial void WarnFailedToSetBudget(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read compute state; falling back to local state.")]
    private static partial void WarnFailedToReadCompute(ILogger logger, Exception exception);
}
