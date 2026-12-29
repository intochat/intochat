using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Cloud.Compute;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.UI.Runtime.Shell.Usage;
using Microsoft.Extensions.Configuration;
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

        var openJson = ViewValidation.Serialize(app.Render());
        Assert.Contains("panel:cloud-subscription", openJson, StringComparison.Ordinal);
        Assert.Contains("progress:cloud-allowance", openJson, StringComparison.Ordinal);
        Assert.Contains("2026-05-01", openJson, StringComparison.Ordinal);
        Assert.Contains("btn:cloud-upgrade-team", openJson, StringComparison.Ordinal);
        Assert.Contains("btn:cloud-manage-billing", openJson, StringComparison.Ordinal);
        Assert.Contains("panel:budget", openJson, StringComparison.Ordinal);

        await app.StartUpgrade(new UsageStartUpgrade("team"));
        Assert.Equal("team", fakeBilling.LastCheckoutTier);
        Assert.Equal("https://checkout.stripe.com/c/pay/cs_test_team", app.State.CloudBillingUrl);
        var checkoutJson = ViewValidation.Serialize(app.Render());
        Assert.Contains("btn:cloud-open-billing-url", checkoutJson, StringComparison.Ordinal);
        Assert.Contains("https://checkout.stripe.com/c/pay/cs_test_team", checkoutJson, StringComparison.Ordinal);

        await app.OpenBillingPortal(new UsageOpenBillingPortal());
        Assert.Equal("https://billing.stripe.com/p/session/bps_test_123", app.State.CloudBillingUrl);
        var portalJson = ViewValidation.Serialize(app.Render());
        Assert.Contains("https://billing.stripe.com/p/session/bps_test_123", portalJson, StringComparison.Ordinal);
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

        var viewJson = ViewValidation.Serialize(app.Render());
        Assert.Contains("banner:cloud-quota", viewJson, StringComparison.Ordinal);
        Assert.Contains("btn:cloud-upgrade-pro", viewJson, StringComparison.Ordinal);
        Assert.DoesNotContain("btn:cloud-manage-billing", viewJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UsageAppDegradesGracefullyOfflineAndKeepsLocalBudgetControls()
    {
        var app = new UsageApp(NullLogger<UsageApp>.Instance, billingClient: null);
        await app.Open(new UsageOpen());
        await app.SetBudget(new UsageSetBudget(50_000_000L));

        Assert.False(app.State.CloudConnected);
        Assert.Equal(50_000_000L, app.State.MonthlyBudgetMicros);

        var viewJson = ViewValidation.Serialize(app.Render());
        Assert.Contains("Offline / Local Only", viewJson, StringComparison.Ordinal);
        Assert.Contains("panel:budget", viewJson, StringComparison.Ordinal);
        Assert.Contains("cap-50", viewJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HttpCloudBillingClientCallsCloudEndpointsWithBearerAuth()
    {
        var seenRequests = new List<(HttpMethod Method, string Path, string? Auth)>();
        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            seenRequests.Add((req.Method, req.RequestUri!.AbsolutePath, req.Headers.Authorization?.ToString()));
            if (req.RequestUri.AbsolutePath == "/billing/v1/usage")
            {
                var payload = JsonSerializer.Serialize(
                    new CloudAccountUsageWire("acct_1", "pro", "active", 1_000_000L, 20_000_000L, 19_000_000L, false, false, FixedPeriodStart, FixedPeriodEnd, true),
                    CloudBillingJsonContext.Default.CloudAccountUsageWire);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                });
            }

            if (req.RequestUri.AbsolutePath == "/billing/v1/checkout")
            {
                var payload = JsonSerializer.Serialize(
                    new CreateBillingCheckoutResponseWire("https://checkout.stripe.com/c/pay/cs_1", "cs_1", "pro"),
                    CloudBillingJsonContext.Default.CreateBillingCheckoutResponseWire);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                });
            }

            if (req.RequestUri.AbsolutePath == "/billing/v1/portal")
            {
                var payload = JsonSerializer.Serialize(
                    new CreateBillingPortalResponseWire("https://billing.stripe.com/p/session/bps_1"),
                    CloudBillingJsonContext.Default.CreateBillingPortalResponseWire);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var httpClient = new HttpClient(handler);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Cloud:BaseUrl"] = "https://cloud.intochat.test",
                ["IntoChatOS:Cloud:EntitlementToken"] = "ent_test_token",
            })
            .Build();

        using var client = new HttpCloudBillingClient(credentials: null, configuration: config, httpClient: httpClient);
        var usage = await client.GetUsageAsync(TestContext.Current.CancellationToken);
        var checkout = await client.CreateCheckoutSessionAsync("pro", ct: TestContext.Current.CancellationToken);
        var portal = await client.CreatePortalSessionAsync(ct: TestContext.Current.CancellationToken);

        Assert.NotNull(usage);
        Assert.Equal("pro", usage.Tier);
        Assert.True(usage.HasBillingCustomer);
        Assert.Equal("https://checkout.stripe.com/c/pay/cs_1", checkout?.CheckoutUrl);
        Assert.Equal("https://billing.stripe.com/p/session/bps_1", portal?.PortalUrl);
        Assert.Equal(3, seenRequests.Count);
        Assert.All(seenRequests, static r => Assert.Equal("Bearer ent_test_token", r.Auth));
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

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }
}
