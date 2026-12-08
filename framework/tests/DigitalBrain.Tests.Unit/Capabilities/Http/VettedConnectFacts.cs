using System.Net;
using System.Text;
using DigitalBrain.Capabilities.Http;

namespace DigitalBrain.Capabilities.Http.Tests.Unit;

// The connect behind every vetted HTTP read: only a public address of the host is connected to,
// an IP in an allow-listed read must be named explicitly, and GetPublic vets every redirect hop.
public sealed class VettedConnectFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task VettedPublicAddressClassificationRedirectsAndBodyCaps()
    {
        AddressClassificationSeparatesPublicLoopbackAndPrivateRanges();
        AHostResolvingOnlyInwardIsRefusedAndAMixedOneKeepsItsPublicAddresses();
        await AnAllowedNameResolvingToLoopbackIsRefusedThroughTheRealHandler();
        await ALiteralIpPassesOnlyWhenTheListNamesIt();
        await ErrorsNameOnlyTheAskedHost();
        await GetPublicFollowsAPublicRedirect();
        foreach (var privateTarget in new[] { "http://169.254.169.254/latest/meta-data/", "http://127.0.0.1/admin", "http://localhost:8080/" })
        {
            await RedirectToPrivateIsRefused(privateTarget);
        }
        await GetPublicReportsMediaTypeAndFinalUrl();
        await BodyOver1MiBIsRefused();
    }

    private static void AddressClassificationSeparatesPublicLoopbackAndPrivateRanges()
    {
        string[] inward =
        [
            "127.0.0.1", "10.1.2.3", "172.16.0.1", "172.31.255.255", "192.168.1.1", "169.254.169.254",
            "0.0.0.0", "224.0.0.1", "::1", "::", "fe80::1", "fc00::1", "fd12:3456::1", "ff02::1",
            "::ffff:127.0.0.1", "::ffff:10.0.0.1", "100.64.0.1", "100.127.255.254", "198.18.0.1",
            "198.19.255.1", "192.0.2.1", "198.51.100.7", "203.0.113.9", "192.88.99.1", "2001:db8::1",
            "2002:c000:0201::1", "3fff::1",
        ];
        Assert.All(inward, ip => Assert.False(HttpHosts.IsPublic(IPAddress.Parse(ip)), ip));

        string[] pub = ["93.184.216.34", "172.32.0.1", "100.128.0.1", "198.20.0.1", "2606:4700::1111"];
        Assert.All(pub, ip => Assert.True(HttpHosts.IsPublic(IPAddress.Parse(ip)), ip));

        foreach (var (ip, expected) in new[]
        {
            ("127.0.0.1", true), ("::1", true), ("::ffff:127.0.0.1", true), ("93.184.216.34", true), ("2606:4700::1111", true),
            ("10.0.0.1", false), ("169.254.169.254", false), ("172.16.0.1", false), ("192.168.1.1", false),
            ("0.0.0.0", false), ("224.0.0.1", false), ("100.64.0.1", false), ("::", false),
            ("fe80::1", false), ("fc00::1", false), ("fd00::1", false), ("ff02::1", false), ("::ffff:169.254.169.254", false),
        })
        {
            Assert.Equal(expected, HttpHosts.IsPublicOrLoopback(IPAddress.Parse(ip)));
        }
    }

    private static void AHostResolvingOnlyInwardIsRefusedAndAMixedOneKeepsItsPublicAddresses()
    {
        Assert.Throws<HostNotAllowedException>(() => VettedConnect.Public("api.x.com", [IPAddress.Loopback, IPAddress.Parse("10.0.0.5")]));
        Assert.Equal([IPAddress.Parse("93.184.216.34")], VettedConnect.Public("api.x.com", [IPAddress.Parse("127.0.0.1"), IPAddress.Parse("93.184.216.34")]));
    }

    // An allowed name the fake resolver points at loopback never opens a socket: the read fails before the request is sent.
    private static async Task AnAllowedNameResolvingToLoopbackIsRefusedThroughTheRealHandler()
    {
        var asked = new List<string>();
        Task<IPAddress[]> Resolve(string host, CancellationToken ct) { asked.Add(host); return Task.FromResult(new[] { IPAddress.Loopback }); }
        using var client = new HttpClient(Egress.Handler(EgressPolicy.Public, EgressHost.Hosted, Resolve));

        var error = await Assert.ThrowsAnyAsync<Exception>(() => new HostBoundHttp(client).GetText(new Uri("http://api.x.com/a"), ["api.x.com"], Ct));

        Assert.Equal(["api.x.com"], asked);
        Assert.True(error is HostNotAllowedException || error.InnerException is HostNotAllowedException, error.ToString());
    }

    private static async Task ALiteralIpPassesOnlyWhenTheListNamesIt()
    {
        var handler = new CountingHandler();
        var http = new HostBoundHttp(new HttpClient(handler));

        await Assert.ThrowsAsync<HostNotAllowedException>(() => http.GetText(new Uri("http://93.184.216.34/a"), ["*"], Ct));
        await Assert.ThrowsAsync<HostNotAllowedException>(() => http.GetText(new Uri("http://[2606:4700::1111]/a"), ["api.x.com"], Ct));
        Assert.Equal("ok", await http.GetText(new Uri("http://93.184.216.34/a"), ["93.184.216.34"], Ct));
        Assert.Equal(1, handler.Count);
    }

    // A redirect that loops names the host the unit asked for, not the one it was sent to.
    private static async Task ErrorsNameOnlyTheAskedHost()
    {
        var hops = 0;
        var handler = new Answering(url => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri($"https://cdn{++hops}.x.com/") } });
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => new HostBoundHttp(new HttpClient(handler)).GetText(new Uri("https://api.x.com/a"), ["*.x.com"], Ct));

        Assert.Contains("api.x.com", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("cdn", error.Message, StringComparison.Ordinal);
    }

    private static async Task GetPublicFollowsAPublicRedirect()
    {
        var asked = new List<Uri>();
        var handler = new Answering(url =>
        {
            asked.Add(url);
            return url.Host == "start.example.org"
                ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://final.example.net/page") } }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("hello", Encoding.UTF8, "text/plain") };
        });
        var http = new HostBoundHttp(new HttpClient(handler));

        var fetched = await http.GetPublic(new Uri("https://start.example.org/go"), Ct);

        Assert.Equal(new Uri("https://final.example.net/page"), fetched.FinalUrl);
        Assert.Equal("text/plain", fetched.MediaType);
        Assert.Equal("hello", fetched.Text);
        Assert.Equal(2, asked.Count);
    }

    private static async Task RedirectToPrivateIsRefused(string privateTarget)
    {
        var asked = new List<Uri>();
        var handler = new Answering(url =>
        {
            asked.Add(url);
            return new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(privateTarget) } };
        });
        var http = new HostBoundHttp(new HttpClient(handler));

        await Assert.ThrowsAsync<HostNotAllowedException>(() => http.GetPublic(new Uri("https://public.example.org/start"), Ct));

        Assert.Single(asked);
    }

    private static async Task GetPublicReportsMediaTypeAndFinalUrl()
    {
        var handler = new Answering(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<h1>Hi</h1>", Encoding.UTF8, "text/html"),
        });
        var http = new HostBoundHttp(new HttpClient(handler));

        var fetched = await http.GetPublic(new Uri("https://docs.example.org/guide"), Ct);

        Assert.Equal(new Uri("https://docs.example.org/guide"), fetched.FinalUrl);
        Assert.Equal("text/html", fetched.MediaType);
        Assert.Equal("<h1>Hi</h1>", fetched.Text);
    }

    private static async Task BodyOver1MiBIsRefused()
    {
        var handler = new Answering(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(new string('x', HostBoundHttp.MaxBytes + 1), Encoding.UTF8, "text/html"),
        });
        var http = new HostBoundHttp(new HttpClient(handler));

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetPublic(new Uri("https://big.example.org/page"), Ct));
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") });
        }
    }

    private sealed class Answering(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request.RequestUri!));
    }
}
