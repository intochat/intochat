using System.Net;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Modules.Apps.Flows;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// The live prober calls the kernel's own candidate host, which runs model-written code: a redirect is its answer, never a hop.
public sealed class LiveHttpProberFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void TheRegisteredProbeClientFollowsNoRedirect()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEngineering();
        using var provider = services.BuildServiceProvider();

        HttpMessageHandler handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(LiveHttpProber.HttpClientName);
        while (handler is DelegatingHandler delegating)
        {
            handler = delegating.InnerHandler!;
        }

        Assert.False(Assert.IsType<SocketsHttpHandler>(handler).AllowAutoRedirect);
    }

    [Fact]
    public async Task TheProberAsksForItsOwnNamedClient()
    {
        var factory = new RecordingFactory();
        var prober = new LiveHttpProber(factory, fallbackClient: null);

        var outcome = await prober.GetAsync("http://127.0.0.1:1/health", "health", ct: Ct);

        Assert.Equal([LiveHttpProber.HttpClientName], factory.Names);
        Assert.True(outcome.Passed);
        Assert.Equal(302, outcome.StatusCode);
    }

    private sealed class RecordingFactory : IHttpClientFactory
    {
        public List<string> Names { get; } = [];

        public HttpClient CreateClient(string name)
        {
            Names.Add(name);
            return new HttpClient(new RedirectingHandler());
        }
    }

    private sealed class RedirectingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://169.254.169.254/") } });
    }
}
