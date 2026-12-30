using System.Globalization;
using System.Text.Json.Serialization;
using IntoChat.Rules;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.Cloud.Compute;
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

[Signal("usage.start-upgrade")]
public sealed partial record UsageStartUpgrade(string Tier = "pro") : Signal;

[Signal("usage.open-billing-portal")]
public sealed partial record UsageOpenBillingPortal : Signal;

[GenerateSerializer, Alias("app.usage.state")]
public sealed partial record UsageAppState(
    [property: Id(0)] long SpentMicros,
    [property: Id(1)] string FormattedUsd,
    [property: Id(2)] string Status,
    [property: Id(3)] ComputeRow[] Rows,
    [property: Id(4)] long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros,
    [property: Id(5)] bool BudgetExceeded = false,
    [property: Id(6)] bool CloudConnected = false,
    [property: Id(7)] string CloudTier = "free",
    [property: Id(8)] string CloudSubscriptionStatus = "inactive",
    [property: Id(9)] long CloudUsedMicros = 0,
    [property: Id(10)] long CloudMonthlyAllowanceMicros = 0,
    [property: Id(11)] bool CloudSoftWarningReached = false,
    [property: Id(12)] bool CloudHardStopReached = false,
    [property: Id(13)] DateTimeOffset? CloudCurrentPeriodEnd = null,
    [property: Id(14)] bool CloudHasBillingCustomer = false,
    [property: Id(15)] string? CloudBillingUrl = null,
    [property: Id(16)] string? CloudBillingNotice = null,
    [property: Id(17)] DateTimeOffset? PeriodResetAt = null,
    [property: Id(18)] ComputeQuotaNotice? CloudQuota = null)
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
        return this with
        {
            SpentMicros = spent,
            FormattedUsd = UsageApp.FormatUsd(spent),
            Status = status,
            Rows = compute.Rows ?? [],
            MonthlyBudgetMicros = compute.MonthlyBudgetMicros,
            BudgetExceeded = compute.BudgetExceeded,
        };
    }

    public UsageAppState ApplyCloudUsage(CloudAccountUsageWire? usage)
    {
        if (usage is null)
        {
            return this with { CloudConnected = false };
        }

        return this with
        {
            CloudConnected = true,
            CloudTier = string.IsNullOrWhiteSpace(usage.Tier) ? "free" : usage.Tier.Trim().ToLowerInvariant(),
            CloudSubscriptionStatus = string.IsNullOrWhiteSpace(usage.SubscriptionStatus) ? "active" : usage.SubscriptionStatus.Trim().ToLowerInvariant(),
            CloudUsedMicros = Math.Max(0L, usage.UsedMicros),
            CloudMonthlyAllowanceMicros = Math.Max(0L, usage.MonthlyAllowanceMicros),
            CloudSoftWarningReached = usage.SoftWarningReached,
            CloudHardStopReached = usage.HardStopReached,
            CloudCurrentPeriodEnd = usage.CurrentPeriodEnd,
            CloudHasBillingCustomer = usage.HasBillingCustomer,
        };
    }
}

[GrainType("app.usage"), Screen("app.usage", Title = "Usage", Icon = "wallet", Category = "System")]
internal sealed partial class UsageApp : Screen<UsageAppState>
{
    private readonly ILogger _logger;
    private readonly ICloudBillingClient? _billingClient;

    [ActivatorUtilitiesConstructor]
    public UsageApp(
        [PersistentState("app-usage", "brain-state")] IPersistentState<UsageAppState> state,
        ILogger<UsageApp> logger,
        ICloudBillingClient? billingClient = null)
        : base(state)
    {
        _logger = logger;
        _billingClient = billingClient;
    }

    internal UsageApp(ILogger<UsageApp> logger, ICloudBillingClient? billingClient = null)
        : this(new InMemoryPersistentState<UsageAppState>(), logger, billingClient)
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
            new("start-upgrade", "Create a Stripe Checkout session to upgrade the IntoChat Cloud plan."),
            new("open-billing-portal", "Open the Stripe Customer Billing Portal to manage subscription and invoices."),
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

    [On]
    public async Task StartUpgrade(UsageStartUpgrade request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tier = string.IsNullOrWhiteSpace(request.Tier) ? "pro" : request.Tier.Trim().ToLowerInvariant();
        if (_billingClient is null)
        {
            await Show(State with
            {
                CloudBillingUrl = null,
                CloudBillingNotice = "IntoChat Cloud billing is unavailable offline. Local compute metering remains active.",
            });
            return;
        }

        try
        {
            var checkout = await _billingClient.CreateCheckoutSessionAsync(tier);
            if (checkout is null || string.IsNullOrWhiteSpace(checkout.CheckoutUrl))
            {
                await Show(State with
                {
                    CloudBillingUrl = null,
                    CloudBillingNotice = $"Unable to start Stripe Checkout for {FormatTierLabel(tier)}. Check your IntoChat Cloud sign-in or try again.",
                });
                return;
            }

            await Show(State with
            {
                CloudBillingUrl = checkout.CheckoutUrl,
                CloudBillingNotice = $"Stripe Checkout ready for {FormatTierLabel(checkout.Tier)}. Open the secure link below to complete your upgrade.",
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnFailedToStartBillingSession(_logger, ex);
            await Show(State with
            {
                CloudBillingUrl = null,
                CloudBillingNotice = "Unable to reach IntoChat Cloud billing right now. Local compute metering remains active.",
            });
        }
    }

    [On]
    public async Task OpenBillingPortal(UsageOpenBillingPortal request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_billingClient is null)
        {
            await Show(State with
            {
                CloudBillingUrl = null,
                CloudBillingNotice = "IntoChat Cloud billing is unavailable offline.",
            });
            return;
        }

        try
        {
            var portal = await _billingClient.CreatePortalSessionAsync();
            if (portal is null || string.IsNullOrWhiteSpace(portal.PortalUrl))
            {
                await Show(State with
                {
                    CloudBillingUrl = null,
                    CloudBillingNotice = "No active Stripe billing profile found. Upgrade a plan first to manage billing.",
                });
                return;
            }

            await Show(State with
            {
                CloudBillingUrl = portal.PortalUrl,
                CloudBillingNotice = "Stripe Billing Portal ready. Open the secure link below to manage your subscription and invoices.",
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnFailedToStartBillingSession(_logger, ex);
            await Show(State with
            {
                CloudBillingUrl = null,
                CloudBillingNotice = "Unable to open Stripe Billing Portal right now.",
            });
        }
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
        CloudAccountUsageWire? cloudUsage = null;
        if (_billingClient is not null)
        {
            try
            {
                cloudUsage = await _billingClient.GetUsageAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                WarnFailedToReadCloudUsage(_logger, ex);
            }
        }

        if (Compute is not { } computeSlot)
        {
            var usd = FormatUsd(State.SpentMicros);
            await Show(State.ApplyCloudUsage(cloudUsage) with { FormattedUsd = usd, Status = $"{statusPrefix} Total: {usd}." });
            return;
        }

        try
        {
            var compute = await computeSlot.Read();
            var rows = compute.Rows ?? [];
            var budget = compute.MonthlyBudgetMicros > 0 ? FormatUsd(compute.MonthlyBudgetMicros) : "uncapped";
            await Show(State.ApplySnapshot(compute, $"{statusPrefix} Total: {FormatUsd(compute.SpentMicros)} / {budget} across {rows.Length} surface(s).").ApplyCloudUsage(cloudUsage));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnFailedToReadCompute(_logger, ex);
            var usd = FormatUsd(State.SpentMicros);
            await Show(State.ApplyCloudUsage(cloudUsage) with { FormattedUsd = usd, Status = $"{statusPrefix} Total: {usd}." });
        }
    }

    public static string FormatUsd(long micros) => string.Create(CultureInfo.InvariantCulture, $"${micros / 1_000_000m:0.00}");

    private static string FormatTierLabel(string tier) => (tier ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "pro" => "Pro",
        "team" => "Team",
        "enterprise" => "Enterprise",
        _ => "Free",
    };

    private static Node BuildCloudSubscriptionPanel(UsageAppState state)
    {
        if (!state.CloudConnected)
        {
            var offlineNodes = new List<Node>
            {
                Layout.HStack(
                    Space.Sm,
                    new Badge("Offline / Local Only", "neutral"),
                    new Text("Sign in to IntoChat Cloud to view your subscription allowance or upgrade. Local compute metering remains active.")),
            };
            if (!string.IsNullOrWhiteSpace(state.CloudBillingNotice))
            {
                offlineNodes.Add(new Banner("banner:cloud-notice", state.CloudBillingNotice, Tone: "info"));
            }

            return Layout.Panel(
                "panel:cloud-subscription",
                title: "Cloud Subscription",
                subtitle: "Managed IntoChat Cloud compute plan & Stripe billing",
                child: Layout.VStack(Space.Sm, [.. offlineNodes]));
        }

        var tierLabel = FormatTierLabel(state.CloudTier);
        var inactiveOrPastDue = state.CloudSubscriptionStatus is "past_due" or "canceled" or "unpaid" or "inactive";
        var statusKind = state.CloudHardStopReached || inactiveOrPastDue
            ? StatusKind.Error
            : state.CloudSoftWarningReached
                ? StatusKind.NeedsYou
                : StatusKind.Done;
        var statusText = state.CloudHardStopReached
            ? "Quota Reached"
            : state.CloudSubscriptionStatus switch
            {
                "past_due" => "Past Due",
                "canceled" => "Canceled",
                "active" => "Active",
                "trialing" => "Trialing",
                _ => state.CloudSubscriptionStatus,
            };

        var allowanceRatio = state.CloudMonthlyAllowanceMicros > 0
            ? Math.Clamp((double)state.CloudUsedMicros / state.CloudMonthlyAllowanceMicros, 0.0, 1.0)
            : 0.0;
        var progressTone = state.CloudHardStopReached ? "error" : state.CloudSoftWarningReached ? "warning" : "accent";
        var renewalText = state.CloudCurrentPeriodEnd is { } periodEnd
            ? string.Create(CultureInfo.InvariantCulture, $" · Renews {periodEnd.UtcDateTime:yyyy-MM-dd}")
            : string.Empty;

        var children = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new Heading($"{tierLabel} Plan", 3, $"{FormatUsd(state.CloudUsedMicros)} / {FormatUsd(state.CloudMonthlyAllowanceMicros)} monthly allowance{renewalText}"),
                new StatusPill(statusKind, statusText)),
            new ProgressBar(
                Key: "progress:cloud-allowance",
                Value: allowanceRatio,
                Label: $"{FormatUsd(state.CloudUsedMicros)} of {FormatUsd(state.CloudMonthlyAllowanceMicros)} used ({allowanceRatio * 100.0:0}%)",
                Tone: progressTone),
        };

        if (state.CloudHardStopReached || inactiveOrPastDue)
        {
            var upgradeTarget = string.Equals(state.CloudTier, "pro", StringComparison.OrdinalIgnoreCase) ? "team" : "pro";
            var bannerMessage = state.CloudHardStopReached
                ? "Monthly IntoChat Cloud compute allowance reached. Upgrade your plan, or switch to local models or a BYO API key in Settings -> AI & Providers."
                : $"IntoChat Cloud subscription is {statusText}. Update billing or switch to local models / BYO API keys in Settings.";
            children.Add(new Banner(
                Key: "banner:cloud-quota",
                Title: state.CloudHardStopReached ? "Cloud Allowance Exhausted" : "Subscription Attention Needed",
                Message: bannerMessage,
                Tone: "error",
                Action: new Button(
                    "btn:cloud-banner-upgrade",
                    $"Upgrade to {FormatTierLabel(upgradeTarget)}",
                    Variant: ButtonVariant.Primary).Sends(new UsageStartUpgrade(upgradeTarget)).WithSize(ControlSize.Sm)));
        }
        else if (state.CloudSoftWarningReached)
        {
            children.Add(new Banner(
                Key: "banner:cloud-soft-warning",
                Title: "Approaching Monthly Allowance",
                Message: "You have used over 80% of this billing period's IntoChat Cloud compute allowance.",
                Tone: "warning"));
        }

        if (!string.IsNullOrWhiteSpace(state.CloudBillingNotice))
        {
            children.Add(new Banner("banner:cloud-notice", state.CloudBillingNotice, Tone: "info"));
        }

        var actions = new List<Node>();
        if (!string.Equals(state.CloudTier, "pro", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(state.CloudTier, "team", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(state.CloudTier, "enterprise", StringComparison.OrdinalIgnoreCase))
        {
            actions.Add(new Button("btn:cloud-upgrade-pro", "Upgrade to Pro", Variant: ButtonVariant.Primary, Icon: "sparkles")
                .Sends(new UsageStartUpgrade("pro"))
                .WithSize(ControlSize.Sm));
        }

        if (!string.Equals(state.CloudTier, "team", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(state.CloudTier, "enterprise", StringComparison.OrdinalIgnoreCase))
        {
            actions.Add(new Button(
                "btn:cloud-upgrade-team",
                "Upgrade to Team",
                Variant: string.Equals(state.CloudTier, "pro", StringComparison.OrdinalIgnoreCase) ? ButtonVariant.Primary : ButtonVariant.Secondary,
                Icon: "sparkles")
                .Sends(new UsageStartUpgrade("team"))
                .WithSize(ControlSize.Sm));
        }

        if (state.CloudHasBillingCustomer)
        {
            actions.Add(new Button("btn:cloud-manage-billing", "Manage billing", Variant: ButtonVariant.Secondary, Icon: "credit-card")
                .Sends(new UsageOpenBillingPortal())
                .WithSize(ControlSize.Sm));
        }

        if (!string.IsNullOrWhiteSpace(state.CloudBillingUrl))
        {
            actions.Add(new Button("btn:cloud-open-billing-url", "Open Stripe in Browser", Variant: ButtonVariant.Primary, Icon: "external-link")
                .WithIntent(IntentKind.OpenWindow, state.CloudBillingUrl)
                .WithSize(ControlSize.Sm));
        }

        if (actions.Count > 0)
        {
            children.Add(Layout.HStack(Space.Sm, [.. actions]));
        }

        return Layout.Panel(
            "panel:cloud-subscription",
            title: "Cloud Subscription",
            subtitle: $"IntoChat Cloud · {tierLabel}{renewalText}",
            child: Layout.VStack(Space.Sm, [.. children]));
    }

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
            BuildCloudSubscriptionPanel(state),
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read IntoChat Cloud usage; continuing with local compute metering.")]
    private static partial void WarnFailedToReadCloudUsage(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to create IntoChat Cloud billing session.")]
    private static partial void WarnFailedToStartBillingSession(ILogger logger, Exception exception);
}
