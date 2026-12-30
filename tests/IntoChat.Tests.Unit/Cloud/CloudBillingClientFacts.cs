using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Cloud.Compute;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace IntoChat.Tests.Unit.Cloud;

public sealed class CloudBillingClientFacts
{
    private static readonly DateTimeOffset FixedPeriodStart = new(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FixedPeriodEnd = new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);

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

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }
}
