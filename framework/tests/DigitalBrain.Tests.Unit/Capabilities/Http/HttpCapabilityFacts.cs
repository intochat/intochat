using System.Reflection;
using System.Text.Json;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Contracts;

namespace DigitalBrain.Capabilities.Http.Tests.Unit;

public sealed class HttpCapabilityFacts
{
    private sealed class FakeHttp(HttpConnectionOptions options) : IHttpRead
    {
        public Task<JsonElement> GetJson(string url, CancellationToken ct)
        {
            HttpHosts.Require(new Uri(url), options.AllowedHosts);
            return Task.FromResult(JsonElement.Parse("""{"ok":true}"""));
        }

        public Task<string> GetText(string url, CancellationToken ct)
        {
            HttpHosts.Require(new Uri(url), options.AllowedHosts);
            return Task.FromResult("ok");
        }
    }

    [Fact]
    public async Task CapabilityContractAndAllowList_EnforceSchemesWildcardsAndIdn()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(CapabilityId.Parse("http@1"), Capability.Http.V1);
        Assert.Equal(Capability.Http.V1, typeof(IHttpRead).GetCustomAttribute<CapabilityAttribute>()!.Id);
        Assert.Equal("http", typeof(IHttpRead).GetCustomAttribute<NeuronAliasAttribute>()!.Alias);

        IHttpRead http = new FakeHttp(new HttpConnectionOptions(["api.example.org"]));
        var e = await Assert.ThrowsAsync<HostNotAllowedException>(() => http.GetJson("https://evil.test/x", ct));
        Assert.Equal("evil.test", e.Host);
        Assert.True((await http.GetJson("https://API.example.org/x", ct)).GetProperty("ok").GetBoolean());

        foreach (var (url, allowed) in new[]
        {
            ("https://api.example.org/a", true),
            ("HTTP://Api.Example.ORG/a", true),
            ("https://x.example.org/a", true),
            ("https://a.b.example.org/a", true),
            ("https://example.org/a", false),
            ("https://notexample.org/a", false),
            ("ftp://api.example.org/a", false),
        })
        {
            string[] hosts = url.Contains("://x.", StringComparison.Ordinal) || url.Contains("a.b.", StringComparison.Ordinal)
                ? ["*.example.org"]
                : ["api.example.org", "*.example.org"];
            if (allowed) { HttpHosts.Require(new Uri(url), hosts); }
            else { Assert.Throws<HostNotAllowedException>(() => HttpHosts.Require(new Uri(url), hosts)); }
        }

        foreach (var entry in new[] { "*.", "*.org", "*.*.example.org", "*..example.org", "*" })
        {
            Assert.Throws<HostNotAllowedException>(() => HttpHosts.Require(new Uri("https://api.example.org/a"), [entry]));
            Assert.Throws<HostNotAllowedException>(() => HttpHosts.Require(new Uri("https://example.org/a"), [entry]));
        }

        HttpHosts.Require(new Uri("https://xn--bcher-kva.example/a"), ["b\u00fccher.example"]);
        HttpHosts.Require(new Uri("https://b\u00fccher.example/a"), ["xn--bcher-kva.example"]);
        HttpHosts.Require(new Uri("https://api.b\u00fccher.example/a"), ["*.xn--bcher-kva.example"]);
        Assert.Throws<HostNotAllowedException>(() => HttpHosts.Require(new Uri("https://bucher.example/a"), ["b\u00fccher.example"]));

        var refusal = Assert.Throws<HostNotAllowedException>(() => HttpHosts.Require(new Uri("https://evil.example/path?token=secret#frag"), ["api.example.org"]));
        Assert.Equal("http host-not-allowed: https://evil.example", refusal.Message);
        Assert.DoesNotContain("secret", refusal.Message, StringComparison.Ordinal);
    }
}
