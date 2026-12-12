#pragma warning disable MEAI001, OPENAI002 // Unit tests for MEAI speech and realtime voice client construction.
using System.ClientModel;
using System.ClientModel.Primitives;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Models.AzureFoundry;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenAI.Audio;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Models;

public sealed class ProviderClientBuilderFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task VoiceClientsShareUnifiedFoundryAndOpenAiAndGoogleBuilders()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AIKeys.AzureFoundryEndpoint] = "https://intochat-dev.services.ai.azure.com",
            })
            .Build();

        var credentials = new FixedAiCredentials()
            .Ready(AiIntegrations.IdOf(AiProvider.OpenAI), "sk-openai")
            .Ready(AiIntegrations.IdOf(AiProvider.Google), "AIza-google");

        var tokenProvider = new StubTokenProvider();
        var builder = new ProviderClientBuilder(
            credentials,
            config,
            new LocalRuntimeInventory([]),
            foundryFactory: new AzureFoundryProviderFactory(() => tokenProvider),
            // The Foundry host is checked before its realtime socket is handed to the SDK; here it resolves to a public address.
            realtimeResolve: static (_, _) => Task.FromResult(new[] { System.Net.IPAddress.Parse("93.184.216.34") }));

        var openAiHear = await builder.CreateSpeechToTextClientAsync("local", KnownModels.Gpt4oTranscribe, Ct);
        Assert.Null(openAiHear.Unavailable);
        Assert.NotNull(openAiHear.Client!.GetService<AudioClient>());

        var googleSpeak = await builder.CreateTextToSpeechClientAsync("local", KnownModels.Gemini38FlashTts, Ct);
        Assert.Null(googleSpeak.Unavailable);
        Assert.IsType<GeminiTextToSpeechClient>(googleSpeak.Client!.GetService<GeminiTextToSpeechClient>());

        Assert.Equal(0, tokenProvider.Requests);
        var foundryTalk = await builder.CreateRealtimeClientAsync("local", KnownModels.FoundryGptRealtime, Ct);
        Assert.Null(foundryTalk.Unavailable);
        Assert.IsType<NativeOpenAiRealtimeClient>(foundryTalk.Client!.GetService<NativeOpenAiRealtimeClient>());
        Assert.NotNull(foundryTalk.Client!.GetService<OpenAI.Realtime.RealtimeClient>());
        Assert.Equal(1, tokenProvider.Requests);
    }

    [Fact]
    public async Task CreateChatClientRejectsTamperedRevisionAndWrapsHostClientWithoutDisposingIt()
    {
        var hostClient = new TrackingChatClient();
        var services = new ServiceCollection();
        services.AddOptions<AIOptions>();
        services.AddSingleton<IAiCredentials>(new FixedAiCredentials());
        services.AddSingleton<IChatClient>(hostClient);

        await using var sp = services.BuildServiceProvider();
        var options = sp.GetRequiredService<IOptionsMonitor<AIOptions>>();
        var inventory = new LocalRuntimeInventory(sp);
        var builder = new ProviderClientBuilder(sp, options, inventory);

        var hostModel = new ResolvedModel(AiProvider.Host, "default", null, null, string.Empty, Abilities.Text | Abilities.Tools, null, null);
        hostModel = hostModel with { Revision = ModelDecisionPolicy.ComputeRevision(hostModel) };

        using (var client = await builder.CreateChatClientAsync(null, hostModel, Ct))
        {
            Assert.NotNull(client);
        }

        Assert.False(hostClient.Disposed);

        var tampered = hostModel with { Model = "tampered" };
        await Assert.ThrowsAsync<ArgumentException>(() => builder.CreateChatClientAsync(null, tampered, Ct));
    }

    [Fact]
    public async Task AzureFoundryAudioRoutePolicyRewritesAudioPathsToDeploymentEndpoints()
    {
        var baseEndpoint = new Uri("https://vlad-3653-resource.services.ai.azure.com/openai/v1");
        var stubToken = new StubTokenProvider();
        var entraRecording = new RecordingTransport("""{"text":"hello group call"}""");
        var entraOptions = new OpenAI.OpenAIClientOptions
        {
            Endpoint = baseEndpoint,
            Transport = entraRecording,
        };
        entraOptions.AddPolicy(
            new AzureFoundryAudioRoutePolicy(baseEndpoint, "gpt-4o-mini-transcribe", useApiKeyHeader: false),
            PipelinePosition.BeforeTransport);

#pragma warning disable OPENAI001
        var entraClient = new OpenAI.OpenAIClient(
            new BearerTokenPolicy(stubToken, AzureFoundryProviderFactory.CognitiveServicesScope),
            entraOptions);
#pragma warning restore OPENAI001

        using var wav = IntoChat.OS.Modules.AI.Calls.Domain.Pcm16Wav.SilentProbe(16_000);
        var stt = entraClient.GetAudioClient("gpt-4o-mini-transcribe").AsISpeechToTextClient();
        var response = await stt.GetTextAsync(wav, cancellationToken: Ct);

        Assert.Equal("hello group call", response.Text);
        Assert.Equal(
            "https://vlad-3653-resource.services.ai.azure.com/openai/deployments/gpt-4o-mini-transcribe/audio/transcriptions?api-version=2025-03-01-preview",
            entraRecording.LastUri?.AbsoluteUri);
        Assert.StartsWith("Bearer ", entraRecording.LastAuthorization, StringComparison.Ordinal);
        Assert.Equal(1, stubToken.Requests);
        Assert.Null(entraRecording.LastApiKey);

        // Keyed Azure AI Foundry rewrites Authorization: Bearer <key> -> api-key: <key> and routes TTS to /openai/deployments/gpt-4o-mini-tts/audio/speech
        var keyedRecording = new RecordingTransport("FAKE_MP3_BYTES");
        var keyedOptions = new OpenAI.OpenAIClientOptions
        {
            Endpoint = baseEndpoint,
            Transport = keyedRecording,
        };
        keyedOptions.AddPolicy(
            new AzureFoundryAudioRoutePolicy(baseEndpoint, "gpt-4o-mini-tts", useApiKeyHeader: true),
            PipelinePosition.BeforeTransport);

        var keyedClient = new OpenAI.OpenAIClient(new ApiKeyCredential("foundry-secret-key"), keyedOptions);
        _ = await keyedClient.GetAudioClient("gpt-4o-mini-tts").GenerateSpeechAsync("Hello everyone", GeneratedSpeechVoice.Alloy, cancellationToken: Ct);

        Assert.Equal(
            "https://vlad-3653-resource.services.ai.azure.com/openai/deployments/gpt-4o-mini-tts/audio/speech?api-version=2025-03-01-preview",
            keyedRecording.LastUri?.AbsoluteUri);
        Assert.Null(keyedRecording.LastAuthorization);
        Assert.Equal("foundry-secret-key", keyedRecording.LastApiKey);
    }

    private sealed class RecordingTransport(string responsePayload) : PipelineTransport
    {
        public Uri? LastUri { get; private set; }
        public string? LastAuthorization { get; private set; }
        public string? LastApiKey { get; private set; }

        protected override PipelineMessage CreateMessageCore() => new RecordingMessage(responsePayload);

        protected override void ProcessCore(PipelineMessage message)
        {
            Capture(message);
        }

        protected override ValueTask ProcessCoreAsync(PipelineMessage message)
        {
            Capture(message);
            return ValueTask.CompletedTask;
        }

        private void Capture(PipelineMessage message)
        {
            LastUri = message.Request.Uri;
            LastAuthorization = message.Request.Headers.TryGetValue("Authorization", out var auth) ? auth : null;
            LastApiKey = message.Request.Headers.TryGetValue("api-key", out var key) ? key : null;
            ((RecordingMessage)message).Complete();
        }
    }

    private sealed class RecordingMessage : PipelineMessage
    {
        private readonly string _payload;

        public RecordingMessage(string payload)
            : base(new StubRequest())
        {
            _payload = payload;
        }

        public void Complete()
        {
            Response = new StubResponse(_payload);
        }
    }

    private sealed class StubRequest : PipelineRequest
    {
        private readonly Dictionary<string, List<string>> _headers = new(StringComparer.OrdinalIgnoreCase);

        protected override BinaryContent? ContentCore { get; set; }
        protected override PipelineRequestHeaders HeadersCore => new StubRequestHeaders(_headers);
        protected override string MethodCore { get; set; } = "POST";
        protected override Uri? UriCore { get; set; }

        public override void Dispose() { }
    }

    private sealed class StubRequestHeaders(Dictionary<string, List<string>> store) : PipelineRequestHeaders
    {
        public override void Add(string name, string value)
        {
            if (!store.TryGetValue(name, out var list))
            {
                list = [];
                store[name] = list;
            }
            list.Add(value);
        }

        public override IEnumerator<KeyValuePair<string, string>> GetEnumerator()
            => store.Select(kv => new KeyValuePair<string, string>(kv.Key, string.Join(",", kv.Value))).GetEnumerator();

        public override bool Remove(string name) => store.Remove(name);

        public override void Set(string name, string value) => store[name] = [value];

        public override bool TryGetValue(string name, out string? value)
        {
            if (store.TryGetValue(name, out var list) && list.Count > 0)
            {
                value = string.Join(",", list);
                return true;
            }
            value = null;
            return false;
        }

        public override bool TryGetValues(string name, out IEnumerable<string>? values)
        {
            if (store.TryGetValue(name, out var list))
            {
                values = list;
                return true;
            }
            values = null;
            return false;
        }
    }

    private sealed class StubResponse : PipelineResponse
    {
        private readonly BinaryData _body;
        private MemoryStream? _stream;

        public StubResponse(string payload)
        {
            _body = BinaryData.FromString(payload);
            _stream = new MemoryStream(_body.ToArray());
        }

        public override int Status => 200;
        public override string ReasonPhrase => "OK";
        public override Stream? ContentStream
        {
            get => _stream;
            set => _stream = value as MemoryStream;
        }
        public override BinaryData Content => _body;
        protected override PipelineResponseHeaders HeadersCore => StubResponseHeaders.Empty;

        public override BinaryData BufferContent(CancellationToken cancellationToken = default) => _body;
        public override ValueTask<BinaryData> BufferContentAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(_body);
        public override void Dispose() => _stream?.Dispose();
    }

    private sealed class StubResponseHeaders : PipelineResponseHeaders
    {
        public static readonly StubResponseHeaders Empty = new();
        public override IEnumerator<KeyValuePair<string, string>> GetEnumerator() => Enumerable.Empty<KeyValuePair<string, string>>().GetEnumerator();
        public override bool TryGetValue(string name, out string? value) { value = null; return false; }
        public override bool TryGetValues(string name, out IEnumerable<string>? values) { values = null; return false; }
    }

    private sealed class TrackingChatClient : IChatClient
    {
        public bool Disposed { get; private set; }
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() => Disposed = true;
    }
}
