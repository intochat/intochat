#pragma warning disable MEAI001 // Speech and realtime voice clients.
using System.ClientModel.Primitives;
using System.Net;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Models;

// #839 review: image generation, Hear, Speak and Talk take the person's provider endpoint too, so they go through the same
// guard as chat: a refused endpoint never gets a request, and the HTTP ones send through the vetted transport.
public sealed class ProviderMediaEndpointFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Inward => new()
    {
        "http://169.254.169.254/v1",
        "https://10.0.0.5/v1",
        "https://[fd00::1]/v1",
        "http://127.0.0.1:1234/v1",
    };

    [Theory]
    [MemberData(nameof(Inward))]
    public async Task ImageGenerationRefusesAnInwardEndpointBeforeAnyRequest(string endpoint)
    {
        var credentials = new FixedAiCredentials().Ready(AiIntegrations.IdOf(AiProvider.OpenAI), "sk-test", endpoint);
        var images = new OpenAIImageGeneration(KnownModels.GptImage1, credentials, new AIOptions());

        await Assert.ThrowsAsync<ArgumentException>(() => images.GenerateAsync("a cat", Ct));
    }

    [Theory]
    [MemberData(nameof(Inward))]
    public async Task HearSpeakAndTalkRefuseAnInwardEndpoint(string endpoint)
    {
        var builder = Builder(endpoint);

        var hear = await builder.CreateSpeechToTextClientAsync("local", KnownModels.Gpt4oTranscribe, Ct);
        var speak = await builder.CreateTextToSpeechClientAsync("local", KnownModels.Gpt4oMiniTts, Ct);
        var talk = await builder.CreateRealtimeClientAsync("local", KnownModels.GptRealtime, Ct);

        Assert.Null(hear.Client);
        Assert.Contains("not an address", hear.Unavailable, StringComparison.Ordinal);
        Assert.Null(speak.Client);
        Assert.Contains("not an address", speak.Unavailable, StringComparison.Ordinal);
        Assert.Null(talk.Client);
        Assert.Contains("not an address", talk.Unavailable, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HearAndSpeakAcceptAPublicEndpoint()
    {
        var builder = Builder("https://203.0.114.10/v1");

        Assert.Null((await builder.CreateSpeechToTextClientAsync("local", KnownModels.Gpt4oTranscribe, Ct)).Unavailable);
        Assert.Null((await builder.CreateTextToSpeechClientAsync("local", KnownModels.Gpt4oMiniTts, Ct)).Unavailable);
    }

    [Fact]
    public void OpenAiOptionsSendThroughTheVettedTransport()
    {
        var options = ProviderEndpointHttp.OpenAI(new AIOptions(), new Uri("https://api.example.test/v1"), TimeSpan.FromSeconds(5));

        Assert.IsType<HttpClientPipelineTransport>(options.Transport);
        Assert.Equal(new Uri("https://api.example.test/v1"), options.Endpoint);
        Assert.Throws<ArgumentException>(() => ProviderEndpointHttp.OpenAI(new AIOptions(), new Uri("http://169.254.169.254/"), null));
    }

    // The realtime socket is dialled by the SDK, so the host's addresses are checked before it is handed the endpoint.
    [Theory]
    [InlineData("10.0.0.5")]
    [InlineData("169.254.169.254")]
    [InlineData("127.0.0.1")]
    [InlineData("::ffff:10.0.0.5")]
    public async Task ARealtimeHostThatResolvesInwardIsRefused(string address)
    {
        var addresses = new[] { IPAddress.Parse("93.184.216.34"), IPAddress.Parse(address) };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ProviderEndpointHttp.RequireRealtime(new Uri("https://realtime.example.test/v1"), new AIOptions(), (_, _) => Task.FromResult(addresses), Ct));
    }

    [Fact]
    public async Task ARealtimeHostThatResolvesOnlyPubliclyPasses()
    {
        var endpoint = new Uri("https://realtime.example.test/v1");

        Assert.Same(endpoint, await ProviderEndpointHttp.RequireRealtime(endpoint, new AIOptions(), (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }), Ct));
    }

    // A host that does not resolve is refused, not handed to the SDK, which would resolve it again unchecked.
    [Fact]
    public async Task ARealtimeHostThatDoesNotResolveIsRefused()
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(() => ProviderEndpointHttp.RequireRealtime(
            new Uri("https://realtime.example.test/v1"),
            new AIOptions(),
            (_, _) => Task.FromException<IPAddress[]>(new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound)),
            Ct));

        Assert.Contains("could not be resolved", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TalkRefusesAnEndpointWhoseHostDoesNotResolve()
    {
        var talk = await Builder("https://realtime.example.test/v1",
            (_, _) => Task.FromException<IPAddress[]>(new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound)))
            .CreateRealtimeClientAsync("local", KnownModels.GptRealtime, Ct);

        Assert.Null(talk.Client);
        Assert.Contains("could not be resolved", talk.Unavailable, StringComparison.Ordinal);
    }
    private static ProviderClientBuilder Builder(string endpoint, DigitalBrain.Capabilities.Http.VettedConnect.Resolver? resolve = null)
    {
        // A hosted kernel: loopback is not reachable.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyCloud })
            .Build();
        var credentials = new FixedAiCredentials().Ready(AiIntegrations.IdOf(AiProvider.OpenAI), "sk-test", endpoint);
        return new ProviderClientBuilder(credentials, configuration, new LocalRuntimeInventory([]), realtimeResolve: resolve);
    }
}
