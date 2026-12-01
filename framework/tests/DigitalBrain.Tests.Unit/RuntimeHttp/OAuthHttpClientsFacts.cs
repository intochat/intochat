using System.Net;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Tests.Unit.RuntimeHttp;

// OAuth token and device endpoints come from connector definitions and integration settings, and every request carries a client
// secret, a code or a refresh token, so no OAuth client may follow a redirect or reach the host's own network.
public sealed class OAuthHttpClientsFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> ClientNames => new()
    {
        OAuthConnectionsOptions.DefaultHttpClientName,
        OAuthConnectionsOptions.DefaultMeteredHttpClientName,
        OAuthConnectionsOptions.DefaultDeviceHttpClientName,
    };

    [Theory]
    [MemberData(nameof(ClientNames))]
    public async Task EveryOAuthClientFollowsNoRedirectAndRefusesLoopbackByDefault(string name)
    {
        using var provider = Services(allowLoopback: false);

        var sockets = Assert.IsType<SocketsHttpHandler>(PrimaryHandler(provider, name));
        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseProxy);
        Assert.NotNull(sockets.ConnectCallback);

        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(name);
        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.PostAsync(new Uri("http://127.0.0.1:9/token"), null, Ct));
        Assert.IsType<HostNotAllowedException>(error.InnerException);
    }

    [Fact]
    public async Task AHostOnThePersonsOwnMachineMayReachLoopback()
    {
        using var provider = Services(allowLoopback: true);
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(OAuthConnectionsOptions.DefaultHttpClientName);

        // Port 9 (discard) is closed: the request gets as far as a refused socket instead of a refusal before any socket.
        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.PostAsync(new Uri("http://127.0.0.1:9/token"), null, Ct));
        Assert.IsNotType<HostNotAllowedException>(error.InnerException);
    }

    [Theory]
    [InlineData("169.254.169.254")]
    [InlineData("10.0.0.5")]
    [InlineData("fd00::1")]
    public async Task ATokenHostThatResolvesInwardIsRefusedAtConnectTime(string address)
    {
        var resolved = IPAddress.Parse(address);
        using var client = new HttpClient(Egress.Handler(EgressPolicy.LoopbackAllowed, EgressHost.Hosted, (_, _) => Task.FromResult(new[] { resolved })));

        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.PostAsync(new Uri("https://login.example.test/token"), null, Ct));

        Assert.IsType<HostNotAllowedException>(error.InnerException);
    }

    private static ServiceProvider Services(bool allowLoopback)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new ModulePriceListRegistry([]));
        services.AddEgressHost(allowLoopback);
        services.AddDigitalBrainOAuthConnections();
        return services.BuildServiceProvider();
    }

    private static HttpMessageHandler PrimaryHandler(IServiceProvider services, string name)
    {
        HttpMessageHandler handler = services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(name);
        while (handler is DelegatingHandler delegating)
        {
            handler = delegating.InnerHandler!;
        }

        return handler;
    }
}
