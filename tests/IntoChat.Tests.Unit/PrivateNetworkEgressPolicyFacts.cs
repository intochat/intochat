using System.Net;
using IntoChat.Sdk.Connectors.Http;
using Xunit;

namespace IntoChat.Tests.Unit;

public sealed class PrivateNetworkEgressPolicyFacts
{
    [Theory]
    [InlineData("192.168.50.38")]
    [InlineData("10.0.0.12")]
    [InlineData("172.16.4.2")]
    [InlineData("100.64.0.5")]
    [InlineData("127.0.0.1")]
    [InlineData("fd00::1")]
    public void PrivateNetworkAllowedPermitsLanTailscaleAndLoopbackWhilePublicBlocksThem(string ipText)
    {
        var ip = IPAddress.Parse(ipText);
        var ownMachine = EgressHost.OwnMachine;
        var hosted = EgressHost.Hosted;

        var privatePolicy = EgressPolicy.PrivateNetworkAllowed;
        var publicPolicy = EgressPolicy.Public;

        Assert.True(HttpHosts.IsPublicOrPrivate(ip));
        Assert.True(privatePolicy.ReachesPrivateNetwork(ownMachine));
        Assert.True(privatePolicy.ReachesLoopback(ownMachine));

        Assert.False(privatePolicy.ReachesPrivateNetwork(hosted));
        Assert.False(privatePolicy.ReachesLoopback(hosted));

        Assert.False(HttpHosts.IsPublic(ip));
        Assert.False(publicPolicy.ReachesPrivateNetwork(ownMachine));
        Assert.False(publicPolicy.ReachesLoopback(ownMachine));
    }

    [Fact]
    public void PrivateNetworkAllowedRejectsCloudMetadataAndLinkLocalAddresses()
    {
        Assert.False(HttpHosts.IsPublicOrPrivate(IPAddress.Parse("169.254.169.254")));
        Assert.False(HttpHosts.IsPublicOrPrivate(IPAddress.Parse("0.0.0.0")));
        Assert.False(HttpHosts.IsPublicOrPrivate(IPAddress.Parse("fe80::1")));
    }
}
