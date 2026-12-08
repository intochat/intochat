using System.Net;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Testing;

namespace DigitalBrain.Capabilities.Http.Tests.Unit;

// Egress.Follow is the one redirect walker: every hop is vetted before it is asked, the limit is the caller's, and a redirect it
// will not follow is an HttpRequestException carrying that redirect's status.
public sealed class EgressFollowFacts
{
    private const string Name = "facts.follow";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Func<Uri, bool> Anywhere = static _ => true;

    [Fact]
    public async Task RedirectWalkerEnforcesHopLimitsLocationResolutionAndInwardRefusals()
    {
        await TheFirstAnswerThatIsNotARedirectIsReadWithTheAddressThatGaveIt();
        foreach (var limit in new[] { 0, 5, 8 })
        {
            await ARedirectPastTheLimitThrowsWithItsStatus(limit);
        }
        await ARedirectWithNoLocationThrowsWithItsStatus();
        foreach (var (location, expected) in new[]
        {
            ("/login", "https://api.example.test/login"),
            ("next", "https://api.example.test/dir/next"),
            ("//cdn.example.test/x", "https://cdn.example.test/x"),
            ("https://other.example.test/y", "https://other.example.test/y"),
        })
        {
            await ALocationResolvesAgainstTheAddressAsked(location, expected);
        }
        await ARefusedHopIsNeverAsked();
        await AFirstAddressThatIsRefusedIsNeverAsked();
        await AHopThatResolvesInwardIsRefusedAtConnect();
    }

    private static async Task TheFirstAnswerThatIsNotARedirectIsReadWithTheAddressThatGaveIt()
    {
        var handler = new Scripted(url => url.AbsolutePath == "/a" ? Redirect("https://cdn.example.test/b") : Ok("done"));
        using var client = new HandlerEgress(handler).Client(Name);

        var (final, body) = await Egress.Follow(client, new Uri("https://api.example.test/a"), Anywhere, 5,
            async (url, response) => (url, await response.Content.ReadAsStringAsync(Ct)), Ct);

        Assert.Equal(new Uri("https://cdn.example.test/b"), final);
        Assert.Equal("done", body);
        Assert.Equal(2, handler.Asked.Count);
    }

    private static async Task ARedirectPastTheLimitThrowsWithItsStatus(int limit)
    {
        var handler = new Scripted(url => Redirect(url.AbsoluteUri));
        using var client = new HandlerEgress(handler).Client(Name);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Egress.Follow(client, new Uri("https://api.example.test/a"), Anywhere, limit, Never, Ct));

        Assert.Equal(HttpStatusCode.Found, error.StatusCode);
        Assert.Equal(limit + 1, handler.Asked.Count);
    }

    private static async Task ARedirectWithNoLocationThrowsWithItsStatus()
    {
        var handler = new Scripted(_ => new HttpResponseMessage(HttpStatusCode.MovedPermanently));
        using var client = new HandlerEgress(handler).Client(Name);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Egress.Follow(client, new Uri("https://api.example.test/a"), Anywhere, 5, Never, Ct));

        Assert.Equal(HttpStatusCode.MovedPermanently, error.StatusCode);
        Assert.Single(handler.Asked);
    }

    private static async Task ALocationResolvesAgainstTheAddressAsked(string location, string expected)
    {
        var handler = new Scripted(url => url.AbsolutePath == "/dir/start" ? RedirectText(location) : Ok("done"));
        using var client = new HandlerEgress(handler).Client(Name);

        var final = await Egress.Follow(client, new Uri("https://api.example.test/dir/start"), Anywhere, 5, static (url, _) => Task.FromResult(url), Ct);

        Assert.Equal(new Uri(expected), final);
        Assert.Equal([new Uri("https://api.example.test/dir/start"), new Uri(expected)], handler.Asked);
    }

    private static async Task ARefusedHopIsNeverAsked()
    {
        var handler = new Scripted(_ => Redirect("http://169.254.169.254/latest/meta-data/"));
        using var client = new HandlerEgress(handler).Client(Name);

        var error = await Assert.ThrowsAsync<HostNotAllowedException>(() => Egress.Follow(client, new Uri("https://api.example.test/a"),
            static hop => HttpHosts.IsAllowedEndpoint(hop, requireHttps: true), 5, Never, Ct));

        Assert.Equal("169.254.169.254", error.Host);
        Assert.Equal([new Uri("https://api.example.test/a")], handler.Asked);
    }

    private static async Task AFirstAddressThatIsRefusedIsNeverAsked()
    {
        var handler = new Scripted(_ => Ok("never"));
        using var client = new HandlerEgress(handler).Client(Name);

        await Assert.ThrowsAsync<HostNotAllowedException>(() => Egress.Follow(client, new Uri("http://10.0.0.5/"),
            static hop => HttpHosts.IsAllowedEndpoint(hop, requireHttps: true), 5, Never, Ct));

        Assert.Empty(handler.Asked);
    }

    private static async Task AHopThatResolvesInwardIsRefusedAtConnect()
    {
        using var client = Egress.Standalone(EgressPolicy.Public, EgressHost.Hosted, static (_, _) => Task.FromResult(new[] { IPAddress.Parse("10.0.0.5") })).Client(Name);

        var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => Egress.Follow(client, new Uri("https://api.example.test/"), Anywhere, 5, Never, Ct));

        Assert.IsType<HostNotAllowedException>(error.InnerException);
        Assert.Null(error.StatusCode);
    }

    private static Task<bool> Never(Uri url, HttpResponseMessage response) => throw new InvalidOperationException("Nothing should be read.");

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static HttpResponseMessage Redirect(string to) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(to) } };

    // The header's own text, so a bare "/path" stays relative on every platform.
    private static HttpResponseMessage RedirectText(string to)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.TryAddWithoutValidation("Location", to);
        return response;
    }

    private sealed class Scripted(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(answer(request.RequestUri!));
        }
    }
}
