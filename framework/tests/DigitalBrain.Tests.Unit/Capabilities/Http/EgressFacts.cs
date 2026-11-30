using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Capabilities.Http.Tests.Unit;

// IEgress is the one source of outbound clients: each named client has a declared policy, and every policy follows no redirect,
// uses no proxy and vets every connection, so a person- or model-named address never reaches the process's own network.
public sealed class EgressFacts
{
    private const string Name = "facts.egress";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> InwardAddresses => new()
    {
        "169.254.169.254",
        "127.0.0.1",
        "10.0.0.5",
        "10.255.255.254",
        "::ffff:127.0.0.1",
        "::ffff:169.254.169.254",
    };

    [Theory]
    [MemberData(nameof(InwardAddresses))]
    public async Task AHostNameThatResolvesInwardIsRefusedBeforeAnySocketOnAHostedProcess(string address)
    {
        foreach (var policy in new[] { EgressPolicy.Public, EgressPolicy.LoopbackAllowed })
        {
            using var client = Egress.Standalone(policy, EgressHost.Hosted, Resolving(address)).Client(Name);

            var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync(new Uri("https://api.example.test/"), Ct));

            Assert.IsType<HostNotAllowedException>(error.InnerException);
        }
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://127.0.0.1:9/")]
    [InlineData("http://10.0.0.5/")]
    [InlineData("http://[::ffff:127.0.0.1]:9/")]
    public async Task ALiteralInwardAddressIsRefusedOnAHostedProcess(string url)
    {
        using var client = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.Hosted).Client(Name);

        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync(new Uri(url), Ct));

        Assert.IsType<HostNotAllowedException>(error.InnerException);
    }

    [Theory]
    [InlineData("http://127.0.0.1:9/")]
    [InlineData("http://[::ffff:127.0.0.1]:9/")]
    public async Task LoopbackIsReachedOnlyByALoopbackAllowedClientOnThePersonsOwnMachine(string url)
    {
        // Port 9 (discard) is closed: an allowed connect gets as far as a refused socket, a refused one never opens a socket.
        using var allowed = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine).Client(Name);
        var reached = await Assert.ThrowsAnyAsync<HttpRequestException>(() => allowed.GetAsync(new Uri(url), Ct));
        Assert.IsNotType<HostNotAllowedException>(reached.InnerException);

        using var publicOnly = Egress.Standalone(EgressPolicy.Public, EgressHost.OwnMachine).Client(Name);
        var refused = await Assert.ThrowsAnyAsync<HttpRequestException>(() => publicOnly.GetAsync(new Uri(url), Ct));
        Assert.IsType<HostNotAllowedException>(refused.InnerException);
    }

    [Theory]
    [InlineData("10.0.0.5")]
    [InlineData("169.254.169.254")]
    public async Task EvenOnThePersonsOwnMachineAPrivateOrMetadataAddressIsRefused(string address)
    {
        using var client = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine, Resolving(address)).Client(Name);

        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync(new Uri("https://models.example.test/"), Ct));

        Assert.IsType<HostNotAllowedException>(error.InnerException);
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://10.0.0.5/admin")]
    [InlineData("http://127.0.0.1/")]
    public async Task ARedirectToAnInternalAddressIsNotFollowed(string location)
    {
        await using var server = await RedirectServer.StartAsync(location, Ct);
        using var client = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine).Client(Name);

        using var response = await client.GetAsync(server.Url, Ct);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(new Uri(location), response.Headers.Location);
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task AFixedHostsClientReachesOnlyItsHostsAndOnlyAtPublicAddresses()
    {
        var policy = EgressPolicy.FixedHosts("api.example.test", "cdn.example.test");

        using var other = Egress.Standalone(policy, EgressHost.OwnMachine, Resolving("93.184.216.34")).Client(Name);
        var notListed = await Assert.ThrowsAnyAsync<HttpRequestException>(() => other.GetAsync(new Uri("https://elsewhere.example.test/"), Ct));
        Assert.IsType<HostNotAllowedException>(notListed.InnerException);

        using var inward = Egress.Standalone(policy, EgressHost.OwnMachine, Resolving("127.0.0.1")).Client(Name);
        var resolvedInward = await Assert.ThrowsAnyAsync<HttpRequestException>(() => inward.GetAsync(new Uri("https://cdn.example.test/"), Ct));
        Assert.IsType<HostNotAllowedException>(resolvedInward.InnerException);

        // A subdomain of a listed host is another host.
        using var sub = Egress.Standalone(policy, EgressHost.OwnMachine, Resolving("93.184.216.34")).Client(Name);
        var subdomain = await Assert.ThrowsAnyAsync<HttpRequestException>(() => sub.GetAsync(new Uri("https://evil.cdn.example.test/"), Ct));
        Assert.IsType<HostNotAllowedException>(subdomain.InnerException);

        Assert.True(policy.Lists("API.Example.Test."));
        Assert.Throws<ArgumentException>(() => EgressPolicy.FixedHosts());
    }

    [Theory]
    [InlineData("*.example.test")]
    [InlineData("*.com")]
    [InlineData("api.*.test")]
    [InlineData("10.0.0.5")]
    [InlineData("[::1]")]
    [InlineData("localhost")]
    [InlineData("")]
    [InlineData("a..test")]
    public void AFixedHostIsOneExactNameNeverAWildcardOrAnAddress(string host)
        => Assert.Throws<ArgumentException>(() => EgressPolicy.FixedHosts(host));

    [Theory]
    [MemberData(nameof(InwardAddresses))]
    public async Task AWebsocketDialledThroughEgressIsVettedAtTheDial(string address)
    {
        using var invoker = Egress.Standalone(EgressPolicy.Public, EgressHost.Hosted, Resolving(address)).Client(Name);
        using var socket = new ClientWebSocket();

        var error = await Assert.ThrowsAnyAsync<Exception>(() => socket.ConnectAsync(new Uri("wss://live.example.test/ws"), invoker, Ct));

        Assert.True(IsRefusal(error), $"Expected a connect-time refusal, got {error}");
    }

    [Fact]
    public void EveryHandlerFollowsNoRedirectUsesNoProxyAndVetsTheConnect()
    {
        foreach (var policy in new[] { EgressPolicy.Public, EgressPolicy.LoopbackAllowed, EgressPolicy.FixedHosts("api.example.test") })
        {
            using var handler = Egress.Handler(policy, EgressHost.OwnMachine);
            Assert.False(handler.AllowAutoRedirect);
            Assert.False(handler.UseProxy);
            Assert.NotNull(handler.ConnectCallback);
        }
    }

    [Fact]
    public async Task ADeclaredClientFollowsItsPolicyAndTheHostAndAnUndeclaredNameIsRefused()
    {
        var services = new ServiceCollection();
        services.AddEgressHost(loopbackReachable: false);
        services.AddEgressClient(Name, EgressPolicy.LoopbackAllowed);
        await using var provider = services.BuildServiceProvider();
        var egress = provider.GetRequiredService<IEgress>();

        using var client = egress.Client(Name);
        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://127.0.0.1:9/"), Ct));
        Assert.IsType<HostNotAllowedException>(error.InnerException);

        Assert.Throws<InvalidOperationException>(() => egress.Client("facts.undeclared"));
    }

    [Fact]
    public void WithoutAHostTheProcessCountsAsHosted()
    {
        var services = new ServiceCollection();
        services.AddEgressClient(Name, EgressPolicy.LoopbackAllowed);
        using var provider = services.BuildServiceProvider();

        Assert.Null(provider.GetService<EgressHost>());
        Assert.False(EgressPolicy.LoopbackAllowed.ReachesLoopback(EgressHost.Hosted));
        Assert.False(EgressPolicy.Public.ReachesLoopback(EgressHost.OwnMachine));
    }

    [Fact]
    public void OneNameHasOnePolicy()
    {
        var services = new ServiceCollection();
        services.AddEgressClient(Name, EgressPolicy.Public);
        services.AddEgressClient(Name, EgressPolicy.Public);

        Assert.Throws<InvalidOperationException>(() => services.AddEgressClient(Name, EgressPolicy.LoopbackAllowed));
        Assert.Single(services, descriptor => descriptor.ImplementationInstance is EgressDeclaration);
    }

    private static VettedConnect.Resolver Resolving(string address)
    {
        var resolved = IPAddress.Parse(address);
        return (_, _) => Task.FromResult(new[] { resolved });
    }

    private static bool IsRefusal(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is HostNotAllowedException)
            {
                return true;
            }
        }

        return false;
    }

    // A one-route server on loopback that answers every request with a redirect to location and counts the requests.
    private sealed class RedirectServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _serving;
        private readonly string _location;
        private int _requests;

        private RedirectServer(TcpListener listener, string location)
        {
            _listener = listener;
            _location = location;
            _serving = Task.Run(ServeAsync);
        }

        public Uri Url => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/start");

        public int Requests => Volatile.Read(ref _requests);

        public static Task<RedirectServer> StartAsync(string location, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return Task.FromResult(new RedirectServer(listener, location));
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            try
            {
                await _serving;
            }
            catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                // Stopped while waiting for a connection.
            }

            _stop.Dispose();
        }

        private async Task ServeAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                using var connection = await _listener.AcceptTcpClientAsync(_stop.Token);
                await using var stream = connection.GetStream();
                var buffer = new byte[4096];
                var read = 0;
                while (read < buffer.Length)
                {
                    var count = await stream.ReadAsync(buffer.AsMemory(read), _stop.Token);
                    if (count == 0)
                    {
                        break;
                    }

                    read += count;
                    if (Encoding.ASCII.GetString(buffer, 0, read).Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                Interlocked.Increment(ref _requests);
                var reply = $"HTTP/1.1 302 Found\r\nLocation: {_location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), _stop.Token);
            }
        }
    }
}
