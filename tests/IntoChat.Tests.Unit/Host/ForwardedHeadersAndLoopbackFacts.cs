using System.Net;
using IntoChat.Host.Http.Surface;
using IntoChat.Kernel;
using IntoChat.Runtime.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Tests.Unit.Host;

public sealed class ForwardedHeadersAndLoopbackFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    [InlineData("10.0.0.0/0")]
    [InlineData("2001:db8::/0")]
    public void CreateOptions_RejectsWildcardKnownNetworks_WithInvalidOperationException(string wildcardCidr)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{ForwardedHeadersSetup.DefaultSection}:ForwardLimit"] = "1",
                [$"{ForwardedHeadersSetup.DefaultSection}:KnownNetworks:0"] = wildcardCidr,
            })
            .Build();

        var ex = Assert.Throws<InvalidOperationException>(() => ForwardedHeadersSetup.CreateOptions(config));
        Assert.Contains("wildcard", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CreateOptions_AcceptsNarrowProxyCidrs_AndPreservesExplicitAllowedHosts()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{ForwardedHeadersSetup.DefaultSection}:ForwardLimit"] = "1",
                [$"{ForwardedHeadersSetup.DefaultSection}:KnownNetworks:0"] = "100.100.0.0/16",
                [$"{ForwardedHeadersSetup.DefaultSection}:KnownNetworks:1"] = "127.0.0.0/8",
                [$"{ForwardedHeadersSetup.DefaultSection}:KnownNetworks:2"] = "::1/128",
                [$"{ForwardedHeadersSetup.DefaultSection}:AllowedHosts:0"] = "os.test.intochat.io",
            })
            .Build();

        var options = ForwardedHeadersSetup.CreateOptions(config);

        Assert.Equal(1, options.ForwardLimit);
        Assert.Equal(3, options.KnownIPNetworks.Count);
        Assert.Equal(["os.test.intochat.io"], options.AllowedHosts);
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedFor));
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedProto));
        Assert.True(options.ForwardedHeaders.HasFlag(ForwardedHeaders.XForwardedHost));
    }

    [Fact]
    public void CreateOptions_RejectsWildcardAllowedHosts()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{ForwardedHeadersSetup.DefaultSection}:KnownNetworks:0"] = "100.100.0.0/16",
                [$"{ForwardedHeadersSetup.DefaultSection}:AllowedHosts:0"] = "*.intochat.io",
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() => ForwardedHeadersSetup.CreateOptions(config));
    }

    [Theory]
    [InlineData("X-Original-For", "198.51.100.10")]
    [InlineData("X-Forwarded-For", "127.0.0.1")]
    [InlineData("Forwarded", "for=127.0.0.1")]
    [InlineData("CF-Connecting-IP", "203.0.113.10")]
    public void LoopbackGuards_RejectRequestsWithForwardingHeaders_EvenFromLoopback(string headerName, string headerValue)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        http.Request.Headers[headerName] = headerValue;

        Assert.False(RuntimeShutdownEndpoints.IsLoopbackRequest(http));
        Assert.False(RuntimeHostDefaults.MayDrain(http));
    }

    [Fact]
    public void LoopbackGuards_AllowDirectLoopbackAndRejectRemoteIps()
    {
        var directV4 = new DefaultHttpContext();
        directV4.Connection.RemoteIpAddress = IPAddress.Loopback;
        Assert.True(RuntimeShutdownEndpoints.IsLoopbackRequest(directV4));
        Assert.True(RuntimeHostDefaults.MayDrain(directV4));

        var directV6 = new DefaultHttpContext();
        directV6.Connection.RemoteIpAddress = IPAddress.IPv6Loopback;
        Assert.True(RuntimeShutdownEndpoints.IsLoopbackRequest(directV6));
        Assert.True(RuntimeHostDefaults.MayDrain(directV6));

        var mappedV4Loopback = new DefaultHttpContext();
        mappedV4Loopback.Connection.RemoteIpAddress = IPAddress.Loopback.MapToIPv6();
        Assert.True(RuntimeShutdownEndpoints.IsLoopbackRequest(mappedV4Loopback));
        Assert.True(RuntimeHostDefaults.MayDrain(mappedV4Loopback));

        var remote = new DefaultHttpContext();
        remote.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.25");
        Assert.False(RuntimeShutdownEndpoints.IsLoopbackRequest(remote));
        Assert.False(RuntimeHostDefaults.MayDrain(remote));
    }

    [Fact]
    public async Task SpoofedLoopbackForwardedHeaders_AreRejectedOnShutdownAndDrain_WhileDirectLoopbackDrainSucceeds()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{ForwardedHeadersSetup.DefaultSection}:ForwardLimit"] = "1",
            [$"{ForwardedHeadersSetup.DefaultSection}:KnownNetworks:0"] = "127.0.0.0/8",
            [$"{ForwardedHeadersSetup.DefaultSection}:KnownNetworks:1"] = "::1/128",
        });

        builder.AddRuntimeDefaults();
        builder.Services.AddForwardedHeadersSetup();

        await using var app = builder.Build();
        app.MapRuntimeProbes();
        RuntimeShutdownEndpoints.Map(app);
        app.MapGet("/remote-ip", static (HttpContext ctx) => Results.Text(ctx.Connection.RemoteIpAddress?.ToString() ?? ""));

        await app.StartAsync(Ct);
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First(), UriKind.Absolute) };

            // Trusted proxy hop appends real client IP (203.0.113.50) after attacker-spoofed leftmost IP (127.0.0.1).
            // With ForwardLimit = 1, ASP.NET Core must preserve 203.0.113.50 as RemoteIpAddress.
            using (var ipReq = new HttpRequestMessage(HttpMethod.Get, "/remote-ip"))
            {
                ipReq.Headers.Add("X-Forwarded-For", "127.0.0.1, 203.0.113.50");
                using var ipRes = await client.SendAsync(ipReq, Ct);
                Assert.Equal(HttpStatusCode.OK, ipRes.StatusCode);
                Assert.Equal("203.0.113.50", await ipRes.Content.ReadAsStringAsync(Ct));
            }

            // Even if a proxy sends X-Forwarded-For: 127.0.0.1, X-Original-For / forwarding headers must block /drain and /runtime/shutdown.
            foreach (var path in new[] { "/drain", "/runtime/shutdown" })
            {
                using var spoofedReq = new HttpRequestMessage(HttpMethod.Post, path);
                spoofedReq.Headers.Add("X-Forwarded-For", "127.0.0.1");
                using var spoofedRes = await client.SendAsync(spoofedReq, Ct);
                Assert.Equal(HttpStatusCode.Forbidden, spoofedRes.StatusCode);

                using var multiHopReq = new HttpRequestMessage(HttpMethod.Post, path);
                multiHopReq.Headers.Add("X-Forwarded-For", "127.0.0.1, 203.0.113.50");
                using var multiHopRes = await client.SendAsync(multiHopReq, Ct);
                Assert.Equal(HttpStatusCode.Forbidden, multiHopRes.StatusCode);
            }

            // Direct loopback request without forwarding headers succeeds on /drain.
            using var directDrain = await client.PostAsync("/drain", content: null, Ct);
            Assert.Equal(HttpStatusCode.Accepted, directDrain.StatusCode);
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
        }
    }
}
