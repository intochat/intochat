using System.Net;
using IntoChat.Host.Http.Surface;
using IntoChat.Kernel;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace IntoChat.Tests.Unit.Security;

public sealed class LoopbackAndForwardedHeadersFacts
{
    [Theory]
    [InlineData("X-Forwarded-For", "127.0.0.1")]
    [InlineData("Forwarded", "for=127.0.0.1")]
    [InlineData("X-Real-IP", "127.0.0.1")]
    [InlineData("CF-Connecting-IP", "203.0.113.10")]
    [InlineData("X-Original-For", "127.0.0.1")]
    public void IsLoopbackRequest_RejectsAnyForwardingHeader(string headerName, string headerValue)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        http.Request.Headers[headerName] = headerValue;

        Assert.False(RuntimeShutdownEndpoints.IsLoopbackRequest(http));
    }

    [Fact]
    public void IsLoopbackRequest_RejectsNullRemoteIpWithoutUnixPeerIdentity()
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = null;

        Assert.False(RuntimeShutdownEndpoints.IsLoopbackRequest(http));
    }

    [Fact]
    public void IsLoopbackRequest_AcceptsLoopbackAndIpv4MappedIpv6Loopback()
    {
        var v4 = new DefaultHttpContext();
        v4.Connection.RemoteIpAddress = IPAddress.Loopback;
        Assert.True(RuntimeShutdownEndpoints.IsLoopbackRequest(v4));

        var v6 = new DefaultHttpContext();
        v6.Connection.RemoteIpAddress = IPAddress.IPv6Loopback;
        Assert.True(RuntimeShutdownEndpoints.IsLoopbackRequest(v6));

        var mapped = new DefaultHttpContext();
        mapped.Connection.RemoteIpAddress = IPAddress.Loopback.MapToIPv6();
        Assert.True(RuntimeShutdownEndpoints.IsLoopbackRequest(mapped));

        var external = new DefaultHttpContext();
        external.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.5");
        Assert.False(RuntimeShutdownEndpoints.IsLoopbackRequest(external));
    }

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    public void ForwardedHeadersSetup_RejectsWildcardZeroPrefixKnownNetworks(string cidr)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{ForwardedHeadersSetup.DefaultSection}:KnownNetworks:0"] = cidr,
            })
            .Build();

        var ex = Assert.Throws<InvalidOperationException>(() => ForwardedHeadersSetup.CreateOptions(config));
        Assert.Contains("/0", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    public void ForwardedHeadersSetup_RejectsUnspecifiedKnownProxies(string ip)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{ForwardedHeadersSetup.DefaultSection}:KnownProxies:0"] = ip,
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() => ForwardedHeadersSetup.CreateOptions(config));
    }
}
