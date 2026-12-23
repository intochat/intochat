using System.Net;
using IntoChat.Capabilities.Http;
using IntoChat.Host.Configuration;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.AI.Tests.Unit;

// A provider endpoint (OpenAI-compatible, Anthropic, Azure AI Foundry, System One) can be typed by a person, and every request
// carries the API key, so the kernel's call must never reach its own network or follow a redirect.
public sealed class ProviderEndpointHttpFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("http://169.254.169.254/v1")]
    [InlineData("https://10.0.0.5/v1")]
    [InlineData("https://[fd00::1]/v1")]
    [InlineData("https://[::ffff:169.254.169.254]/v1")]
    [InlineData("https://user:key@api.example.test/v1")]
    [InlineData("ftp://api.example.test/v1")]
    [InlineData("http://127.0.0.1:1234/v1")]
    [InlineData("http://localhost:1234/v1")]
    public void AnEndpointTheKernelMayNotCallIsRefusedBeforeAnyRequest(string endpoint)
        => Assert.Throws<ArgumentException>(() => ProviderEndpointHttp.Require(new Uri(endpoint), new AIOptions()));

    [Theory]
    [InlineData("https://api.openai.com/v1", false)]
    [InlineData("https://my-proxy.example.test/v1", false)]
    [InlineData("http://127.0.0.1:1234/v1", true)]
    [InlineData("http://localhost:1234/v1", true)]
    public void APublicEndpointAndALocalKernelsLoopbackPass(string endpoint, bool loopbackReachable)
    {
        var uri = new Uri(endpoint);
        Assert.Same(uri, ProviderEndpointHttp.Require(uri, new AIOptions { EgressHost = loopbackReachable ? EgressHost.OwnMachine : EgressHost.Hosted }));
    }

    [Theory]
    [InlineData("169.254.169.254")]
    [InlineData("10.0.0.5")]
    [InlineData("127.0.0.1")]
    [InlineData("::ffff:10.0.0.5")]
    public async Task AHostNameThatResolvesInwardIsRefusedAtConnectTime(string address)
    {
        var resolved = IPAddress.Parse(address);
        using var client = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.Hosted, (_, _) => Task.FromResult(new[] { resolved })).Client(ProviderEndpointHttp.HttpClientName);

        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync(new Uri("https://api.example.test/v1/models"), Ct));

        Assert.IsType<HostNotAllowedException>(error.InnerException);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task TheProviderClientRefusesLoopbackOnAHostedKernel(bool loopbackReachable, bool refused)
    {
        using var client = ProviderEndpointHttp.Client(new AIOptions { EgressHost = loopbackReachable ? EgressHost.OwnMachine : EgressHost.Hosted });

        // Port 9 (discard) is closed: a local kernel gets as far as a refused socket, a hosted one is refused before any socket.
        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://127.0.0.1:9/v1/models"), Ct));
        Assert.Equal(refused, error.InnerException is HostNotAllowedException);
    }

    [Theory]
    [InlineData(IntoChatOSNames.TopologyCloud, false)]
    [InlineData(IntoChatOSNames.TopologyLocal, true)]
    public void LoopbackIsReachableOnlyFromALocalKernel(string topology, bool expected)
    {
        using var provider = AiServices(topology);

        Assert.Equal(expected, provider.GetRequiredService<IOptions<AIOptions>>().Value.LoopbackReachable);
    }

    [Fact]
    public void LoopbackReachableIsNeverReadFromSettings()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyCloud,
                [$"{AIKeys.Options}:LoopbackReachable"] = "true",
            })
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration);
        services.AddOptions<AIOptions>().Bind(configuration.GetSection(AIKeys.Options));
        AIModule.RegisterAiClientDefaults(services);
        using var provider = services.BuildServiceProvider();

        Assert.False(provider.GetRequiredService<IOptions<AIOptions>>().Value.LoopbackReachable);
    }

    [Theory]
    [InlineData(IntoChatOSNames.TopologyCloud, true)]
    [InlineData(IntoChatOSNames.TopologyLocal, false)]
    public async Task TheSystemOneClientIsGuardedAndAHostedKernelRefusesLoopback(string topology, bool refused)
    {
        using var provider = AiServices(topology, withModule: true);
        var primary = PrimaryHandler(provider, HttpSystemOne.HttpClientName);
        var sockets = Assert.IsType<SocketsHttpHandler>(primary);
        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseProxy);

        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(HttpSystemOne.HttpClientName);
        // Port 9 (discard) is closed: a local kernel gets as far as a refused socket, a hosted one is refused before any socket.
        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://127.0.0.1:9/v1/systemone"), Ct));
        Assert.Equal(refused, error.InnerException is HostNotAllowedException);
    }

    private static ServiceProvider AiServices(string topology, bool withModule = false)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = topology })
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddOptions<AIOptions>();
        if (withModule)
        {
            AIModule.ConfigureServices(services, configuration);
        }
        else
        {
            AIModule.RegisterAiClientDefaults(services);
        }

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
