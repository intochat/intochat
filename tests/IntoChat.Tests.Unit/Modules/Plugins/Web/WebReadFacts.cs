using System.Net;
using System.Text;
using IntoChat.Capabilities.Http;
using IntoChat.Neurons;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Web;

public sealed class WebReadFacts
{
    [Theory]
    [InlineData("https://www.google.com/search?q=x")]
    [InlineData("https://google.de/search?q=x")]
    [InlineData("https://www.google.co.uk/search?q=dotnet")]
    public async Task GoogleSearchPagesAreRefused(string url)
    {
        await using var harness = CreateHarness(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var error = await Assert.ThrowsAsync<ArgumentException>(() => harness.Reader.Read(new Uri(url)));
        Assert.Contains("Google", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RedirectToPrivateIsRefused()
    {
        await using var harness = CreateHarness(_ => new HttpResponseMessage(HttpStatusCode.Found)
        {
            Headers = { Location = new Uri("http://169.254.169.254/latest/meta-data") },
        });

        await Assert.ThrowsAsync<HostNotAllowedException>(() => harness.Reader.Read(new Uri("https://public.example.org/go")));
    }

    [Fact]
    public async Task HtmlPageComesBackAsMarkdown()
    {
        var body = """<title>Doc</title><h1>Doc</h1><p>Hello world</p>""" + new string('a', 450);
        await using var harness = CreateHarness(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/html"),
        });

        var page = await harness.Reader.Read(new Uri("https://docs.example.org/start"));

        Assert.Equal(new Uri("https://docs.example.org/start"), page.Url);
        Assert.Equal("Doc", page.Title);
        Assert.Contains("Hello world", page.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APdfIsRefusedWithItsType()
    {
        await using var harness = CreateHarness(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("%PDF-1.7", Encoding.UTF8, "application/pdf"),
        });

        var error = await Assert.ThrowsAsync<ArgumentException>(() => harness.Reader.Read(new Uri("https://docs.example.org/spec.pdf")));
        Assert.Contains("application/pdf", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JsonAndPlainTextAreSupportedAndClipped()
    {
        await using var harness = CreateHarness(
            url => url.AbsolutePath == "/data.json"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"ok":true}""", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('z', 200), Encoding.UTF8, "text/plain") },
            maxMarkdownChars: 50);

        var jsonPage = await harness.Reader.Read(new Uri("https://api.example.org/data.json"));
        Assert.Contains("```json\n{\"ok\":true}\n```", jsonPage.Markdown, StringComparison.Ordinal);

        var textPage = await harness.Reader.Read(new Uri("https://api.example.org/long.txt"));
        Assert.Contains("[… clipped at 50 characters]", textPage.Markdown, StringComparison.Ordinal);
    }

    private static Harness CreateHarness(
        Func<Uri, HttpResponseMessage> responder,
        int maxMarkdownChars = 32_000)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHttpClientFactory>(new FakeHttpClientFactory(new ScriptedHandler(responder)));
        services.Configure<WebModuleOptions>(o => o.MaxMarkdownChars = maxMarkdownChars);
        var provider = services.BuildServiceProvider();

        var os = TestHost.Local(o => o.Services = provider);
        os.Register<Reading.WebReadNeuron>();

        var reader = os.Get<IWebRead>(new NeuronId(new BrainId("facts"), "web.read", IWebRead.DefaultKey));
        var scope = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("facts", "facts", new BrainId("facts")));
        return new Harness(os, provider, reader, scope);
    }

    private sealed class Harness(TestHost os, ServiceProvider services, IWebRead reader, IDisposable callerScope) : IAsyncDisposable
    {
        public IWebRead Reader => reader;

        public async ValueTask DisposeAsync()
        {
            callerScope.Dispose();
            await os.DisposeAsync();
            await services.DisposeAsync();
        }
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ScriptedHandler(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request.RequestUri!));
    }
}
