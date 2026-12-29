using System.Net;
using IntoChat.Host.Http;
using IntoChat.Kernel;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Sdk.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Security;

public sealed class RuntimeShutdownEndpointsFacts
{
    private const string ValidToken = "test-presence-token-0123456789abcdef";

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    public void IsLoopbackRequest_LoopbackIpWithoutForwardingHeaders_ReturnsTrue(string ip)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(ip);

        Assert.True(RuntimeShutdownEndpoints.IsLoopbackRequest(http));
    }

    [Theory]
    [InlineData("10.0.0.5")]
    [InlineData("203.0.113.42")]
    [InlineData("2001:db8::1")]
    public void IsLoopbackRequest_NonLoopbackIp_ReturnsFalse(string ip)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(ip);

        Assert.False(RuntimeShutdownEndpoints.IsLoopbackRequest(http));
    }

    [Fact]
    public void IsLoopbackRequest_NullRemoteIpWithoutUnixSocket_ReturnsFalse()
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = null;

        Assert.False(RuntimeShutdownEndpoints.IsLoopbackRequest(http));
    }

    [Theory]
    [InlineData("X-Forwarded-For", "127.0.0.1")]
    [InlineData("Forwarded", "for=127.0.0.1")]
    [InlineData("X-Real-IP", "127.0.0.1")]
    [InlineData("CF-Connecting-IP", "203.0.113.10")]
    [InlineData("X-Original-For", "127.0.0.1")]
    public void IsLoopbackRequest_LoopbackIpWithForwardingHeader_ReturnsFalse(string headerName, string headerValue)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        http.Request.Headers[headerName] = headerValue;

        Assert.False(RuntimeShutdownEndpoints.IsLoopbackRequest(http));
    }

    [Fact]
    public void IsLoopbackRequest_AttestedUnixDomainSocket_ReturnsTrue()
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = null;
        http.Features.Set<IUnixPeerIdentityFeature>(
            new StubUnixPeerIdentityFeature(new UnixPeerIdentity(1234, 1000, 1000), isUnixDomainSocket: true));

        Assert.True(RuntimeShutdownEndpoints.IsLoopbackRequest(http));
    }

    [Theory]
    [InlineData("X-Forwarded-For", "203.0.113.42")]
    [InlineData("Forwarded", "for=203.0.113.42")]
    public void IsLoopbackRequest_AttestedUnixDomainSocketWithForwardingHeader_ReturnsFalse(string headerName, string headerValue)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = null;
        http.Features.Set<IUnixPeerIdentityFeature>(
            new StubUnixPeerIdentityFeature(new UnixPeerIdentity(1234, 1000, 1000), isUnixDomainSocket: true));
        http.Request.Headers[headerName] = headerValue;

        Assert.False(RuntimeShutdownEndpoints.IsLoopbackRequest(http));
    }

    [Fact]
    public void IsLoopbackRequest_UnattestedUnixDomainSocket_RequiresPeerOnLinux()
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = null;
        http.Features.Set<IUnixPeerIdentityFeature>(
            new StubUnixPeerIdentityFeature(peer: null, isUnixDomainSocket: true));

        Assert.Equal(!OperatingSystem.IsLinux(), RuntimeShutdownEndpoints.IsLoopbackRequest(http));
    }

    [Fact]
    public async Task LoopbackPresenceFilter_UnauthenticatedLoopbackTcp_Returns401()
    {
        var http = CreateHttpContext(IPAddress.Loopback, new StubPresenceProof(ValidToken));
        var (result, nextCalled) = await InvokeFilterAsync(http);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Theory]
    [InlineData("X-Forwarded-For", "203.0.113.42")]
    [InlineData("Forwarded", "for=203.0.113.42")]
    public async Task LoopbackPresenceFilter_LoopbackWithForwardingHeader_Returns403EvenWithValidProof(string headerName, string headerValue)
    {
        var http = CreateHttpContext(IPAddress.Loopback, new StubPresenceProof(ValidToken));
        http.Request.Headers[PresenceProof.HeaderName] = ValidToken;
        http.Request.Headers[headerName] = headerValue;

        var (result, nextCalled) = await InvokeFilterAsync(http);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task LoopbackPresenceFilter_NullRemoteIpWithoutUnixSocket_Returns403()
    {
        var http = CreateHttpContext(remoteIp: null, new StubPresenceProof(ValidToken));
        http.Request.Headers[PresenceProof.HeaderName] = ValidToken;

        var (result, nextCalled) = await InvokeFilterAsync(http);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Theory]
    [InlineData(PresenceProof.HeaderName, ValidToken)]
    [InlineData(PresenceProof.LegacyHeaderName, ValidToken)]
    [InlineData("Authorization", "Bearer " + ValidToken)]
    public async Task LoopbackPresenceFilter_AuthenticatedLoopbackTcp_Returns200(string headerName, string headerValue)
    {
        var http = CreateHttpContext(IPAddress.Loopback, new StubPresenceProof(ValidToken));
        http.Request.Headers[headerName] = headerValue;

        var (result, nextCalled) = await InvokeFilterAsync(http);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task LoopbackPresenceFilter_AuthenticatedAttestedUnixSocket_Returns200()
    {
        var http = CreateHttpContext(remoteIp: null, new StubPresenceProof(ValidToken));
        http.Features.Set<IUnixPeerIdentityFeature>(
            new StubUnixPeerIdentityFeature(new UnixPeerIdentity(1234, 1000, 1000), isUnixDomainSocket: true));
        http.Request.Headers[PresenceProof.HeaderName] = ValidToken;

        var (result, nextCalled) = await InvokeFilterAsync(http);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    private static DefaultHttpContext CreateHttpContext(IPAddress? remoteIp, IPresenceProof proof)
    {
        var services = new ServiceCollection()
            .AddSingleton(proof)
            .BuildServiceProvider();

        var http = new DefaultHttpContext { RequestServices = services };
        http.Connection.RemoteIpAddress = remoteIp;
        return http;
    }

    private static async Task<(object? Result, bool NextCalled)> InvokeFilterAsync(HttpContext http)
    {
        var filter = new LoopbackPresenceFilter();
        var nextCalled = false;
        var result = await filter.InvokeAsync(
            new DefaultEndpointFilterInvocationContext(http),
            _ =>
            {
                nextCalled = true;
                return ValueTask.FromResult<object?>(Results.Ok());
            });
        return (result, nextCalled);
    }

    private sealed class StubUnixPeerIdentityFeature(UnixPeerIdentity? peer, bool isUnixDomainSocket) : IUnixPeerIdentityFeature
    {
        public UnixPeerIdentity? Peer { get; } = peer;
        public bool IsUnixDomainSocket { get; } = isUnixDomainSocket;
    }

    private sealed class StubPresenceProof(string token) : IPresenceProof
    {
        public string Token { get; } = token;

        public bool MatchesHeader(string? candidate)
            => string.Equals(candidate, Token, StringComparison.Ordinal);

        public string IssueCookieValue() => Token;

        public bool MatchesCookie(string? cookieValue)
            => string.Equals(cookieValue, Token, StringComparison.Ordinal);
    }
}
