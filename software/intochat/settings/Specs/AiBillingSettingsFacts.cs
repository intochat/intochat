using IntoChat.Sdk.Cloud.Compute;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Internal;
using IntoChat.Software.Settings.Internal.Panes;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

public sealed class AiBillingSettingsFacts
{
    private static readonly DateTimeOffset FixedPeriodStart = new(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FixedPeriodEnd = new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AiProvidersScreenRendersCloudBillingAndOpensCheckoutAndPortal()
    {
        var fakeBilling = new FakeCloudBillingClient
        {
            Usage = new CloudAccountUsageWire(
                AccountId: "acct_settings",
                Tier: "free",
                SubscriptionStatus: "active",
                UsedMicros: 450_000L,
                MonthlyAllowanceMicros: 500_000L,
                RemainingMicros: 50_000L,
                SoftWarningReached: true,
                HardStopReached: false,
                PeriodStart: FixedPeriodStart,
                CurrentPeriodEnd: FixedPeriodEnd,
                HasBillingCustomer: true),
            CheckoutResponse = new CreateBillingCheckoutResponseWire(
                CheckoutUrl: "https://checkout.stripe.com/c/pay/cs_settings_pro",
                SessionId: "cs_settings_pro",
                Tier: "pro"),
            PortalResponse = new CreateBillingPortalResponseWire(
                PortalUrl: "https://billing.stripe.com/p/session/bps_settings"),
        };

        var state = new InMemoryPersistentState<AiProvidersState>();
        var screen = new AiProvidersScreen(state, billingClient: fakeBilling);

        await screen.On(new RefreshCloudBillingSignal());
        Assert.True(state.State.CloudBillingConnected);
        Assert.Equal("free", state.State.CloudPlanTier);

        var initialJson = ViewValidation.Serialize(screen.Preview(state.State));
        Assert.Contains("section:cloud-billing", initialJson, StringComparison.Ordinal);
        Assert.Contains("progress:settings-cloud-allowance", initialJson, StringComparison.Ordinal);
        Assert.Contains("btn:settings-upgrade-pro", initialJson, StringComparison.Ordinal);
        Assert.Contains("btn:settings-manage-billing", initialJson, StringComparison.Ordinal);

        await screen.On(new StartCloudUpgradeSignal("pro"));
        Assert.Equal("pro", fakeBilling.LastTier);
        var checkoutJson = ViewValidation.Serialize(screen.Preview(state.State));
        Assert.Contains("btn:settings-open-billing-url", checkoutJson, StringComparison.Ordinal);
        Assert.Contains("https://checkout.stripe.com/c/pay/cs_settings_pro", checkoutJson, StringComparison.Ordinal);

        await screen.On(new OpenCloudBillingPortalSignal());
        var portalJson = ViewValidation.Serialize(screen.Preview(state.State));
        Assert.Contains("https://billing.stripe.com/p/session/bps_settings", portalJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AiProvidersScreenDegradesGracefullyWhenOffline()
    {
        var state = new InMemoryPersistentState<AiProvidersState>();
        var screen = new AiProvidersScreen(state, billingClient: null);

        await screen.On(new RefreshCloudBillingSignal());
        Assert.False(state.State.CloudBillingConnected);

        var viewJson = ViewValidation.Serialize(screen.Preview(state.State));
        Assert.Contains("section:cloud-billing", viewJson, StringComparison.Ordinal);
        Assert.Contains("Offline / Local Only", viewJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsScreenRoutesBillingAndSubscriptionAliasesToAiPane()
    {
        var state = new InMemoryPersistentState<SettingsShellState>();
        var screen = new SettingsScreen(state, IntoChat.Testing.TestSovereignHome.Temporary());

        await screen.On(new SettingsOpen(Section: "billing"));
        Assert.Equal("ai", state.State.ActivePane);

        await screen.On(new SelectSettingsPane(Pane: "subscription"));
        Assert.Equal("ai", state.State.ActivePane);
    }

    private sealed class FakeCloudBillingClient : ICloudBillingClient
    {
        public CloudAccountUsageWire? Usage { get; set; }
        public CreateBillingCheckoutResponseWire? CheckoutResponse { get; set; }
        public CreateBillingPortalResponseWire? PortalResponse { get; set; }
        public string? LastTier { get; private set; }

        public ValueTask<CloudAccountUsageWire?> GetUsageAsync(CancellationToken ct = default)
            => ValueTask.FromResult(Usage);

        public ValueTask<CreateBillingCheckoutResponseWire?> CreateCheckoutSessionAsync(
            string tier,
            string? successUrl = null,
            string? cancelUrl = null,
            CancellationToken ct = default)
        {
            LastTier = tier;
            return ValueTask.FromResult(CheckoutResponse);
        }

        public ValueTask<CreateBillingPortalResponseWire?> CreatePortalSessionAsync(
            string? returnUrl = null,
            CancellationToken ct = default)
            => ValueTask.FromResult(PortalResponse);
    }
}
