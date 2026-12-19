using System.Net;
using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Capabilities.Http.Tests.Unit;

public sealed class EgressFacts
{
    private const string Name = "facts.egress";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> InwardAddresses => new()
    {
        "169.254.169.254", "127.0.0.1", "10.0.0.5", "10.255.255.254", "::ffff:127.0.0.1", "::ffff:169.254.169.254",
    };

    [Theory]
    [MemberData(nameof(InwardAddresses))]
    public async Task AHostNameThatResolvesInwardIsRefusedBeforeAnySocketOnAHostedProcess(string address)
    {
        foreach (var policy in new[] { EgressPolicy.Public, EgressPolicy.LoopbackAllowed })
        {
            using var client = Egress.Standalone(policy, EgressHost.Hosted, EgressRedirectServer.Resolving(address)).Client(Name);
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
        using var client = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine, EgressRedirectServer.Resolving(address)).Client(Name);
        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync(new Uri("https://models.example.test/"), Ct));
        Assert.IsType<HostNotAllowedException>(error.InnerException);
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://10.0.0.5/admin")]
    [InlineData("http://127.0.0.1/")]
    public async Task ARedirectToAnInternalAddressIsNotFollowed(string location)
    {
        await using var server = await EgressRedirectServer.StartAsync(location, Ct);
        using var client = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine).Client(Name);
        using var response = await client.GetAsync(server.Url, Ct);

        Assert.Equal((HttpStatusCode.Found, new Uri(location), 1), (response.StatusCode, response.Headers.Location, server.Requests));
    }

    [Fact]
    public async Task AFixedHostsClientReachesOnlyItsHostsAndOnlyAtPublicAddresses()
    {
        var policy = EgressPolicy.FixedHosts("api.example.test", "cdn.example.test");

        using var other = Egress.Standalone(policy, EgressHost.OwnMachine, EgressRedirectServer.Resolving("93.184.216.34")).Client(Name);
        var notListed = await Assert.ThrowsAnyAsync<HttpRequestException>(() => other.GetAsync(new Uri("https://elsewhere.example.test/"), Ct));
        Assert.IsType<HostNotAllowedException>(notListed.InnerException);

        using var inward = Egress.Standalone(policy, EgressHost.OwnMachine, EgressRedirectServer.Resolving("127.0.0.1")).Client(Name);
        var resolvedInward = await Assert.ThrowsAnyAsync<HttpRequestException>(() => inward.GetAsync(new Uri("https://cdn.example.test/"), Ct));
        Assert.IsType<HostNotAllowedException>(resolvedInward.InnerException);

        using var sub = Egress.Standalone(policy, EgressHost.OwnMachine, EgressRedirectServer.Resolving("93.184.216.34")).Client(Name);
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
        using var invoker = Egress.Standalone(EgressPolicy.Public, EgressHost.Hosted, EgressRedirectServer.Resolving(address)).Client(Name);
        using var socket = new ClientWebSocket();
        var error = await Assert.ThrowsAnyAsync<Exception>(() => socket.ConnectAsync(new Uri("wss://live.example.test/ws"), invoker, Ct));
        Assert.True(EgressRedirectServer.IsRefusal(error), $"Expected a connect-time refusal, got {error}");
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
}
