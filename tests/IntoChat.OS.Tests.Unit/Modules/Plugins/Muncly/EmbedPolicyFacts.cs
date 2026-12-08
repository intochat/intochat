using System.Net;
using DigitalBrain.Capabilities.Http;
using IntoChat.Muncly;
using IntoChat.Muncly.Screens;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Tests.Unit.Components.Muncly;

// The embed check is a request the kernel makes to an address a person typed, so it must never reach the kernel's own network.
public sealed class EmbedPolicyFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("http://169.254.169.254/")]
    [InlineData("https://169.254.169.254/metadata/instance")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://10.0.0.5/")]
    [InlineData("https://10.0.0.5/")]
    [InlineData("http://[::1]/")]
    [InlineData("https://[::ffff:169.254.169.254]/")]
    [InlineData("https://100.64.0.1/")]
    [InlineData("http://crm.example.test/")]
    [InlineData("https://user:secret@crm.example.test/")]
    [InlineData("ftp://crm.example.test/")]
    [InlineData("/relative")]
    public async Task AnAddressTheKernelMayNotCallIsRefusedAndOpenedExternally(string url)
    {
        var resolver = new RecordingResolver(IPAddress.Parse("203.0.113.10"));
        using var client = Egress.Standalone(EmbedPolicy.Reach, EgressHost.Hosted, resolver.Resolve).Client(EmbedPolicy.HttpClientName);

        Assert.True(await EmbedPolicy.CheckAsync(client, url, new RecordingLogger(), Ct));
        Assert.Equal(0, resolver.Calls);
    }

    [Theory]
    [InlineData("10.0.0.5")]
    [InlineData("169.254.169.254")]
    [InlineData("127.0.0.1")]
    [InlineData("::ffff:10.0.0.5")]
    [InlineData("fd00::1")]
    public async Task AHostNameThatResolvesInwardIsRefusedAtConnectTime(string address)
    {
        var resolver = new RecordingResolver(IPAddress.Parse(address));
        using var client = Egress.Standalone(EmbedPolicy.Reach, EgressHost.Hosted, resolver.Resolve).Client(EmbedPolicy.HttpClientName);

        Assert.True(await EmbedPolicy.CheckAsync(client, "https://crm.example.test/", new RecordingLogger(), Ct));
        Assert.Equal(1, resolver.Calls);
        Assert.Equal("crm.example.test", resolver.LastHost);
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("https://10.0.0.5/admin")]
    [InlineData("http://crm.example.test/login")]
    public async Task ARedirectToAnAddressTheKernelMayNotCallIsNotFollowed(string location)
    {
        var stub = new StubHandler(_ => Redirect(location));
        using var client = new HttpClient(stub);

        Assert.True(await EmbedPolicy.CheckAsync(client, "https://crm.example.test/", new RecordingLogger(), Ct));
        Assert.Single(stub.Requests);
    }

    [Fact]
    public async Task ARedirectThatNeverEndsIsNotFollowedForever()
    {
        var stub = new StubHandler(request => Redirect(new Uri(request.RequestUri!, "/again").AbsoluteUri));
        using var client = new HttpClient(stub);

        Assert.True(await EmbedPolicy.CheckAsync(client, "https://crm.example.test/", new RecordingLogger(), Ct));
        Assert.Equal(EmbedPolicy.MaxRedirects + 1, stub.Requests.Count);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("DENY", true)]
    public async Task APublicHttpsOriginIsAskedAndAnsweredByItsHeaders(string? frameOptions, bool blocked)
    {
        var stub = new StubHandler(request => request.RequestUri!.AbsolutePath == "/" ? Redirect("/login") : Page(frameOptions));
        using var client = new HttpClient(stub);

        Assert.Equal(blocked, await EmbedPolicy.CheckAsync(client, "https://crm.example.test/", new RecordingLogger(), Ct));
        Assert.Equal(["https://crm.example.test/", "https://crm.example.test/login"], stub.Requests.Select(static u => u.AbsoluteUri));
    }

    [Fact]
    public async Task ASiteThatDoesNotAnswerStillGetsTheFrame()
    {
        var stub = new StubHandler(_ => throw new HttpRequestException("unreachable"));
        using var client = new HttpClient(stub);

        var log = new RecordingLogger();

        Assert.False(await EmbedPolicy.CheckAsync(client, "https://crm.example.test/", log, Ct));
        Assert.Contains(log.Messages, static m => m.Contains("trying the frame", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheRegisteredClientIsGuardedAndAHostedKernelRefusesLoopback()
    {
        using var services = Services(IntoChatOSNames.TopologyCloud);
        var primary = PrimaryHandler(services);
        var sockets = Assert.IsType<SocketsHttpHandler>(primary);
        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseProxy);
        Assert.NotNull(sockets.ConnectCallback);

        var client = services.GetRequiredService<IEgress>().Client(EmbedPolicy.HttpClientName);
        Assert.True(await EmbedPolicy.CheckAsync(client, "http://127.0.0.1:9/", new RecordingLogger(), Ct));
    }

    private static ServiceProvider Services(string topology)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = topology })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        MunclyModule.ConfigureServices(services, configuration);
        return services.BuildServiceProvider();
    }

    private static HttpMessageHandler PrimaryHandler(IServiceProvider services)
    {
        HttpMessageHandler handler = services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(EmbedPolicy.HttpClientName);
        while (handler is DelegatingHandler delegating)
        {
            handler = delegating.InnerHandler!;
        }

        return handler;
    }

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }

    private static HttpResponseMessage Page(string? frameOptions)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK);
        if (frameOptions is not null)
        {
            response.Headers.Add("X-Frame-Options", frameOptions);
        }

        return response;
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    private sealed class RecordingResolver(params IPAddress[] addresses)
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public string? LastHost { get; private set; }

        public Task<IPAddress[]> Resolve(string host, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            LastHost = host;
            Interlocked.Increment(ref _calls);
            return Task.FromResult(addresses);
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(answer(request));
        }
    }
}
