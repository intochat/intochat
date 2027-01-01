using System.Net;
using System.Text;
using IntoChat.Software.Browser;
using IntoChat.Software.Browser.Contracts;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Capabilities.Secrets;
using IntoChat.Sdk.Secrets;
using IntoChat.Provisioning.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Tests.Unit.Security;

public sealed class Wave1SdkSecretsAndHttpFacts
{
    [Fact]
    public async Task BraveSearch_WithSecretSlotAuthAndRingZeroProxy_ResolvesSecretAtSocketEdgeOnly()
    {
        string? observedToken = null;
        var stubTransport = new StubHandler(req =>
        {
            observedToken = req.Headers.TryGetValues("X-Subscription-Token", out var vals)
                ? vals.FirstOrDefault()
                : null;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"web":{"results":[{"title":"IntoChat","url":"https://intochat.ai","description":"Cognitive OS"}]}}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });

        var proxyBridge = new SlotProxyAuthBridge(
            (slot, _) => ValueTask.FromResult<string?>(slot.EndsWith("provider:brave", StringComparison.Ordinal) ? "real-brave-secret-42" : null),
            ["api.search.brave.com"]);
        var ringZeroHandler = new SlotProxyDelegatingHandler(proxyBridge) { InnerHandler = stubTransport };
        var authHandler = new SecretSlotAuthHandler(SecretHeaderBinding.Header("X-Subscription-Token", "provider:brave"))
        {
            InnerHandler = ringZeroHandler,
        };

        using var http = new HttpClient(authHandler) { BaseAddress = new Uri("https://api.search.brave.com/res/v1/") };
        using var response = await http.GetAsync("web/search?q=intochat", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("real-brave-secret-42", observedToken);
    }

    [Fact]
    public async Task BraveSearch_WithMissingSecret_ThrowsSecretNotConfiguredException()
    {
        var stubTransport = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var proxyBridge = new SlotProxyAuthBridge(
            (_, _) => ValueTask.FromResult<string?>(null),
            ["api.search.brave.com"]);
        var ringZeroHandler = new SlotProxyDelegatingHandler(proxyBridge) { InnerHandler = stubTransport };
        var authHandler = new SecretSlotAuthHandler(SecretHeaderBinding.Header("X-Subscription-Token", "provider:brave"))
        {
            InnerHandler = ringZeroHandler,
        };

        using var http = new HttpClient(authHandler) { BaseAddress = new Uri("https://api.search.brave.com/res/v1/") };

        await Assert.ThrowsAsync<SecretNotConfiguredException>(
            () => http.GetAsync("web/search?q=intochat", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PollyHttpResilienceHandler_RetriesTransient503AndSucceeds()
    {
        var attempts = 0;
        var stubTransport = new StubHandler(_ =>
        {
            attempts++;
            return attempts == 1
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") };
        });

        var resilience = new PollyHttpResilienceHandler(HttpResilienceProfile.Standard) { InnerHandler = stubTransport };
        using var http = new HttpClient(resilience);

        using var response = await http.GetAsync("https://example.com/ping", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void BrowserPackage_DeclaresBraveAndTavilySecretsAndAllowedEgressHosts()
    {
        var descriptor = BrowserSoftware.Descriptor;
        Assert.Contains(descriptor.Secrets, s => s.Key == "provider:brave");
        Assert.Contains(descriptor.Secrets, s => s.Key == "provider:tavily");
        Assert.Contains("api.search.brave.com", descriptor.AllowedEgressSniHosts);
        Assert.Contains("api.tavily.com", descriptor.AllowedEgressSniHosts);
    }

    [Fact]
    public async Task SecretSlotAuthHandler_SkipsSecretInjectionOnCleartextPrivateLanHttp_WhilePreservingHttpsAndLoopback()
    {
        string? observedPrivateLanAuth = "unexpected";
        string? observedHttpsAuth = null;
        string? observedLoopbackAuth = null;

        var stubTransport = new StubHandler(req =>
        {
            var authHeader = req.Headers.Authorization?.ToString();
            if (req.RequestUri?.Host == "192.168.50.38")
            {
                observedPrivateLanAuth = authHeader;
            }
            else if (string.Equals(req.RequestUri?.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                observedHttpsAuth = authHeader;
            }
            else if (req.RequestUri?.IsLoopback == true)
            {
                observedLoopbackAuth = authHeader;
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var authHandler = new SecretSlotAuthHandler(SecretHeaderBinding.Bearer("provider.intochat.api_key"))
        {
            InnerHandler = stubTransport,
        };

        using var http = new HttpClient(authHandler);
        using var r1 = await http.GetAsync("http://192.168.50.38:8000/v1/models", TestContext.Current.CancellationToken);
        using var r2 = await http.GetAsync("https://spark.example.com/v1/models", TestContext.Current.CancellationToken);
        using var r3 = await http.GetAsync("http://127.0.0.1:8000/v1/models", TestContext.Current.CancellationToken);

        Assert.Null(observedPrivateLanAuth);
        Assert.Equal("Bearer secret://owner/provider.intochat.api_key", observedHttpsAuth);
        Assert.Equal("Bearer secret://owner/provider.intochat.api_key", observedLoopbackAuth);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
