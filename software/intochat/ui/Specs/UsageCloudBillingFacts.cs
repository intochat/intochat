using IntoChat.Sdk.Cloud.Compute;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.UI.Runtime.Shell.Usage;
using IntoChat.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace IntoChat.Software.UI.Specs;

public sealed class UsageCloudBillingFacts
{
    private static readonly DateTimeOffset FixedPeriodStart = new(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FixedPeriodEnd = new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task UsageAppRendersCloudPlanAndCreatesCheckoutAndPortalIntents()
    {
        var fakeBilling = new FakeCloudBillingClient
        {
            Usage = new CloudAccountUsageWire(
                AccountId: "acct_123",
                Tier: "pro",
                SubscriptionStatus: "active",
                UsedMicros: 5_000_000L,
                MonthlyAllowanceMicros: 20_000_000L,
                RemainingMicros: 15_000_000L,
                SoftWarningReached: false,
                HardStopReached: false,
                PeriodStart: FixedPeriodStart,
                CurrentPeriodEnd: FixedPeriodEnd,
                HasBillingCustomer: true),
            CheckoutResponse = new CreateBillingCheckoutResponseWire(
                CheckoutUrl: "https://checkout.stripe.com/c/pay/cs_test_team",
                SessionId: "cs_test_team",
                Tier: "team"),
            PortalResponse = new CreateBillingPortalResponseWire(
                PortalUrl: "https://billing.stripe.com/p/session/bps_test_123"),
        };

        var app = new UsageApp(NullLogger<UsageApp>.Instance, fakeBilling);
        await app.Open(new UsageOpen());

        Assert.True(app.State.CloudConnected);
        Assert.Equal("pro", app.State.CloudTier);
        Assert.True(app.State.CloudHasBillingCustomer);

        var openView = ViewQuery.From(app.Render());
        var cloudPanel = openView.Find("panel:cloud-subscription");
        cloudPanel.AssertHasKey("progress:cloud-allowance");
        cloudPanel.AssertContainsText("2026-05-01");
        cloudPanel.AssertHasKey("btn:cloud-upgrade-team");
        cloudPanel.AssertHasKey("btn:cloud-manage-billing");
        openView.AssertHasKey("panel:budget");

        await app.StartUpgrade(new UsageStartUpgrade("team"));
        Assert.Equal("team", fakeBilling.LastCheckoutTier);
        Assert.Equal("https://checkout.stripe.com/c/pay/cs_test_team", app.State.CloudBillingUrl);
        var checkoutView = ViewQuery.From(app.Render());
        checkoutView.Find("btn:cloud-open-billing-url")
            .AssertContainsStringValue("https://checkout.stripe.com/c/pay/cs_test_team");

        await app.OpenBillingPortal(new UsageOpenBillingPortal());
        Assert.Equal("https://billing.stripe.com/p/session/bps_test_123", app.State.CloudBillingUrl);
        var portalView = ViewQuery.From(app.Render());
        portalView.Find("btn:cloud-open-billing-url")
            .AssertContainsStringValue("https://billing.stripe.com/p/session/bps_test_123");
    }

    [Fact]
    public async Task UsageAppShowsQuotaBannerOnHardStop()
    {
        var fakeBilling = new FakeCloudBillingClient
        {
            Usage = new CloudAccountUsageWire(
                AccountId: "acct_free",
                Tier: "free",
                SubscriptionStatus: "active",
                UsedMicros: 500_000L,
                MonthlyAllowanceMicros: 500_000L,
                RemainingMicros: 0L,
                SoftWarningReached: true,
                HardStopReached: true,
                PeriodStart: FixedPeriodStart,
                CurrentPeriodEnd: null,
                HasBillingCustomer: false),
        };

        var app = new UsageApp(NullLogger<UsageApp>.Instance, fakeBilling);
        await app.Refresh(new UsageRefresh());

        var view = ViewQuery.From(app.Render());
        view.AssertHasKey("banner:cloud-quota");
        view.AssertHasKey("btn:cloud-upgrade-pro");
        view.AssertNoKey("btn:cloud-manage-billing");
    }

    [Fact]
    public async Task UsageAppDegradesGracefullyOfflineAndKeepsLocalBudgetControls()
    {
        var app = new UsageApp(NullLogger<UsageApp>.Instance, billingClient: null);
        await app.Open(new UsageOpen());
        await app.SetBudget(new UsageSetBudget(50_000_000L));

        Assert.False(app.State.CloudConnected);
        Assert.Equal(50_000_000L, app.State.MonthlyBudgetMicros);

        var view = ViewQuery.From(app.Render());
        view.AssertContainsText("Offline / Local Only");
        var budgetPanel = view.Find("panel:budget");
        budgetPanel.AssertContainsStringValue("cap-50");
    }

    private sealed class FakeCloudBillingClient : ICloudBillingClient
    {
        public CloudAccountUsageWire? Usage { get; set; }
        public CreateBillingCheckoutResponseWire? CheckoutResponse { get; set; }
        public CreateBillingPortalResponseWire? PortalResponse { get; set; }
        public string? LastCheckoutTier { get; private set; }

        public ValueTask<CloudAccountUsageWire?> GetUsageAsync(CancellationToken ct = default)
            => ValueTask.FromResult(Usage);

        public ValueTask<CreateBillingCheckoutResponseWire?> CreateCheckoutSessionAsync(
            string tier,
            string? successUrl = null,
            string? cancelUrl = null,
            CancellationToken ct = default)
        {
            LastCheckoutTier = tier;
            return ValueTask.FromResult(CheckoutResponse);
        }

        public ValueTask<CreateBillingPortalResponseWire?> CreatePortalSessionAsync(
            string? returnUrl = null,
            CancellationToken ct = default)
            => ValueTask.FromResult(PortalResponse);
    }
}
