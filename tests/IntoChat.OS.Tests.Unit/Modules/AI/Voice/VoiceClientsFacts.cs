#pragma warning disable MEAI001, OPENAI002 // Unit tests for MEAI speech and realtime voice client resolution.
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Models.AzureFoundry;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OpenAI.Audio;
using IntoChat.OS.Tests.Unit.Modules.AI.Models;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Voice;

public sealed class VoiceClientsFacts
{
    private const string Brain = "local";
    private static readonly ConversationId Conversation = ConversationId.Parse("main");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IDisposable EnterPerson()
        => IntoChat.OS.Tests.TestEdge.Authority.Enter(
            IntoChat.OS.Tests.TestEdge.Authority.Person(Brain, Brain, new BrainId(Brain)));

    [Fact]
    public async Task DeviceSpeakComesFromTheRuntime()
    {
        var stub = new StubRuntime(
            id: RuntimeId.SherpaOnnx,
            installed: [KnownModels.Kokoro82M],
            speakClient: new StubSpeakClient());
        using var caller = EnterPerson();
        var (os, clients) = CreateClients(
            topology: IntoChatOSNames.TopologyLocal,
            runtimes: [stub],
            roles: KnownModels.Defaults,
            pickedSpeak: KnownModels.Kokoro82M.Id);
        await using var _ = os;

        var result = await clients.Speak(Brain, Ct);

        Assert.Null(result.Unavailable);
        Assert.Equal(KnownModels.Kokoro82M.Id, result.Model);
        Assert.NotNull(result.Client);
        Assert.Same(stub.SpeakClient, result.Client!.GetService<StubSpeakClient>());
    }

    [Fact]
    public async Task CloudHearIsOpenAiAudio()
    {
        using var caller = EnterPerson();
        var (os, clients) = CreateClients(
            topology: IntoChatOSNames.TopologyCloud,
            runtimes: [],
            roles: KnownModels.Defaults,
            pickedHear: KnownModels.Gpt4oTranscribe.Id,
            credentials: new FixedAiCredentials().Ready(AiIntegrations.IdOf(AiProvider.OpenAI), "sk-test-key"));
        await using var _ = os;

        var result = await clients.Hear(Brain, Ct);

        Assert.Null(result.Unavailable);
        Assert.Equal(KnownModels.Gpt4oTranscribe.Id, result.Model);
        Assert.NotNull(result.Client);
        Assert.NotNull(result.Client!.GetService<AudioClient>());
        Assert.Equal("openai", result.Client.GetService<SpeechToTextClientMetadata>()?.ProviderName);
    }

    [Fact]
    public async Task UnboundTalkOnTheDeviceIsLocalTalk()
    {
        var hearRuntime = new StubRuntime(
            id: RuntimeId.FoundryLocal,
            installed: [KnownModels.WhisperLargeV3Turbo],
            hearClient: new StubHearClient());
        var speakRuntime = new StubRuntime(
            id: RuntimeId.SherpaOnnx,
            installed: [KnownModels.Kokoro82M],
            speakClient: new StubSpeakClient());
        using var caller = EnterPerson();
        var (os, clients) = CreateClients(
            topology: IntoChatOSNames.TopologyLocal,
            runtimes: [hearRuntime, speakRuntime],
            roles: KnownModels.Defaults,
            pickedHear: KnownModels.WhisperLargeV3Turbo.Id,
            pickedSpeak: KnownModels.Kokoro82M.Id,
            vad: new StubVadDetector(ready: true),
            chatClient: new StubChatClient());
        await using var _ = os;

        var talk = await clients.Talk(Brain, Conversation, Ct);

        Assert.Null(talk.Unavailable);
        Assert.Null(talk.Client);
        Assert.NotNull(talk.Cascaded);
        Assert.True(talk.IsReady);
        Assert.True(talk.RecordsItself);
        Assert.Equal(16_000, talk.InputRate);
    }

    [Fact]
    public async Task CloudTalkIsOpenAiRealtime()
    {
        var openAiCloudRoles = new RoleMap(
            KnownModels.Defaults.Device,
            KnownModels.Defaults.Cloud.SetItem(ModelRole.Talk, KnownModels.GptRealtime.Id));
        using var caller = EnterPerson();
        var (os, clients) = CreateClients(
            topology: IntoChatOSNames.TopologyCloud,
            runtimes: [],
            roles: openAiCloudRoles,
            credentials: new FixedAiCredentials().Ready(AiIntegrations.IdOf(AiProvider.OpenAI), "sk-test-key"));
        await using var _ = os;

        var talk = await clients.Talk(Brain, Conversation, Ct);

        Assert.Null(talk.Unavailable);
        Assert.NotNull(talk.Client);
        Assert.IsType<NativeOpenAiRealtimeClient>(talk.Client!.GetService<NativeOpenAiRealtimeClient>());
        Assert.NotNull(talk.Client!.GetService<OpenAI.Realtime.RealtimeClient>());
        Assert.False(talk.RecordsItself);
        Assert.Equal(KnownModels.GptRealtime.Id, talk.Model);
        Assert.Equal(24_000, talk.InputRate);
    }

    [Fact]
    public async Task TalkWithoutSpeakSaysWhy()
    {
        var hearRuntime = new StubRuntime(
            id: RuntimeId.FoundryLocal,
            installed: [KnownModels.WhisperLargeV3Turbo],
            hearClient: new StubHearClient());
        using var caller = EnterPerson();
        var (os, clients) = CreateClients(
            topology: IntoChatOSNames.TopologyLocal,
            runtimes: [hearRuntime],
            roles: KnownModels.Defaults,
            pickedHear: KnownModels.WhisperLargeV3Turbo.Id,
            pickedSpeak: KnownModels.Kokoro82M.Id,
            vad: new StubVadDetector(ready: true),
            chatClient: new StubChatClient());
        await using var _ = os;

        var talk = await clients.Talk(Brain, Conversation, Ct);

        Assert.Null(talk.Client);
        Assert.NotNull(talk.Unavailable);
        Assert.Contains("Speak", talk.Unavailable, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResampleKeepsDuration()
        => Assert.Equal(24_000 * 2, Pcm16.Resample(new byte[16_000 * 2], 16_000, 24_000).Length);

    [Fact]
    public void WavHeaderNamesTheRate()
    {
        var wav = Pcm16.Wav(new byte[4], 24_000);
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal(24_000, BitConverter.ToInt32(wav, 24));
        Assert.Equal(48, wav.Length);
    }

    [Fact]
    public async Task FoundryHearSpeakAndTalkWorkWithKeylessEntraId()
    {
        var foundryRoles = new RoleMap(
            ImmutableDictionary<ModelRole, ModelId>.Empty,
            ImmutableDictionary<ModelRole, ModelId>.Empty
                .Add(ModelRole.Chat, KnownModels.FoundryDeepSeekV32.Id)
                .Add(ModelRole.Hear, KnownModels.FoundryGpt4oTranscribe.Id)
                .Add(ModelRole.Speak, KnownModels.FoundryGpt4oMiniTts.Id)
                .Add(ModelRole.Talk, KnownModels.FoundryGptRealtime.Id));

        using var caller = EnterPerson();
        var (os, clients) = CreateClients(
            topology: IntoChatOSNames.TopologyLocal,
            runtimes: [],
            roles: foundryRoles,
            pickedHear: KnownModels.FoundryGpt4oTranscribe.Id,
            pickedSpeak: KnownModels.FoundryGpt4oMiniTts.Id,
            foundryEndpoint: "https://intochat-dev.services.ai.azure.com",
            foundryFactory: new AzureFoundryProviderFactory(static () => new StubTokenProvider()));
        await using var _ = os;

        var hear = await clients.Hear(Brain, Ct);
        Assert.Null(hear.Unavailable);
        Assert.Equal(KnownModels.FoundryGpt4oTranscribe.Id, hear.Model);
        Assert.NotNull(hear.Client!.GetService<AudioClient>());

        var speak = await clients.Speak(Brain, Ct);
        Assert.Null(speak.Unavailable);
        Assert.Equal(KnownModels.FoundryGpt4oMiniTts.Id, speak.Model);
        Assert.NotNull(speak.Client!.GetService<AudioClient>());

        var talk = await clients.Talk(Brain, Conversation, Ct);
        Assert.Null(talk.Unavailable);
        Assert.Equal(KnownModels.FoundryGptRealtime.Id, talk.Model);
        Assert.False(talk.RecordsItself);
        Assert.Equal(24_000, talk.InputRate);
        Assert.IsType<NativeOpenAiRealtimeClient>(talk.Client!.GetService<NativeOpenAiRealtimeClient>());
        Assert.NotNull(talk.Client!.GetService<OpenAI.Realtime.RealtimeClient>());
    }

    [Fact]
    public async Task CloudSteppedTalkFallsBackToEnergyVadWithoutSileroOnnx()
    {
        var cloudSteppedRoles = new RoleMap(
            ImmutableDictionary<ModelRole, ModelId>.Empty,
            ImmutableDictionary<ModelRole, ModelId>.Empty
                .Add(ModelRole.Chat, KnownModels.FoundryDeepSeekV32.Id)
                .Add(ModelRole.Hear, KnownModels.FoundryGpt4oTranscribe.Id)
                .Add(ModelRole.Speak, KnownModels.FoundryGpt4oMiniTts.Id));

        using var caller = EnterPerson();
        var (os, clients) = CreateClients(
            topology: IntoChatOSNames.TopologyLocal,
            runtimes: [],
            roles: cloudSteppedRoles,
            pickedHear: KnownModels.FoundryGpt4oTranscribe.Id,
            pickedSpeak: KnownModels.FoundryGpt4oMiniTts.Id,
            vad: null,
            chatClient: new StubChatClient(),
            foundryEndpoint: "https://intochat-dev.services.ai.azure.com",
            foundryFactory: new AzureFoundryProviderFactory(static () => new StubTokenProvider()));
        await using var _ = os;

        var talk = await clients.Talk(Brain, Conversation, Ct);

        Assert.Null(talk.Unavailable);
        Assert.Null(talk.Client);
        Assert.NotNull(talk.Cascaded);
        Assert.True(talk.IsReady);
        Assert.True(talk.RecordsItself);
        Assert.Equal(16_000, talk.InputRate);
    }

    [Fact]
    public async Task GoogleHearSpeakAndTalkResolveGeminiClients()
    {
        var googleRoles = new RoleMap(
            ImmutableDictionary<ModelRole, ModelId>.Empty,
            ImmutableDictionary<ModelRole, ModelId>.Empty
                .Add(ModelRole.Hear, KnownModels.Gemini35Transcribe.Id)
                .Add(ModelRole.Speak, KnownModels.Gemini38FlashTts.Id)
                .Add(ModelRole.Talk, KnownModels.Gemini38Live.Id));

        using var caller = EnterPerson();
        var (os, clients) = CreateClients(
            topology: IntoChatOSNames.TopologyCloud,
            runtimes: [],
            roles: googleRoles,
            pickedHear: KnownModels.Gemini35Transcribe.Id,
            pickedSpeak: KnownModels.Gemini38FlashTts.Id,
            credentials: new FixedAiCredentials().Ready(AiIntegrations.IdOf(AiProvider.Google), "AIza-test-google-key"));
        await using var _ = os;

        var hear = await clients.Hear(Brain, Ct);
        Assert.Null(hear.Unavailable);
        Assert.Equal(KnownModels.Gemini35Transcribe.Id, hear.Model);
        Assert.IsType<GeminiSpeechToTextClient>(hear.Client!.GetService<GeminiSpeechToTextClient>());

        var speak = await clients.Speak(Brain, Ct);
        Assert.Null(speak.Unavailable);
        Assert.Equal(KnownModels.Gemini38FlashTts.Id, speak.Model);
        Assert.IsType<GeminiTextToSpeechClient>(speak.Client!.GetService<GeminiTextToSpeechClient>());

        var talk = await clients.Talk(Brain, Conversation, Ct);
        Assert.Null(talk.Unavailable);
        Assert.Equal(KnownModels.Gemini38Live.Id, talk.Model);
        Assert.False(talk.RecordsItself);
        Assert.Equal(16_000, talk.InputRate);
        Assert.IsType<GeminiLiveRealtimeClient>(talk.Client!.GetService<GeminiLiveRealtimeClient>());
    }

    [Fact]
    public async Task LocalTalkWiresOnToolEventCallbackThroughVoiceClients()
    {
        var hearRuntime = new StubRuntime(
            id: RuntimeId.FoundryLocal,
            installed: [KnownModels.WhisperLargeV3Turbo],
            hearClient: new StubHearClient());
        var speakRuntime = new StubRuntime(
            id: RuntimeId.SherpaOnnx,
            installed: [KnownModels.Kokoro82M],
            speakClient: new StubSpeakClient());

        Func<TalkTool, CancellationToken, Task>? capturedCallback = null;
        using var caller = EnterPerson();
        StubCatalogNeuron.ConfiguredRoles = KnownModels.Defaults;
        StubCatalogNeuron.Picked = new Dictionary<ModelRole, ModelId?>
        {
            [ModelRole.Hear] = KnownModels.WhisperLargeV3Turbo.Id,
            [ModelRole.Speak] = KnownModels.Kokoro82M.Id,
            [ModelRole.Chat] = KnownModels.Qwen35.Id,
        };

        await using var os = TestOS.Local().Register<StubCatalogNeuron>();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal })
            .Build();

        var clients = new VoiceClients(
            new TestOsNeuronProxies(os),
            [hearRuntime, speakRuntime],
            new FixedAiCredentials(),
            config,
            vad: new StubVadDetector(ready: true),
            publicEndpoints: null,
            chatFactory: (_, _, onToolEvent, _) =>
            {
                capturedCallback = onToolEvent;
                return Task.FromResult<IChatClient?>(new StubChatClient());
            });

        var talk = await clients.Talk(Brain, Conversation, Ct);
        Assert.NotNull(talk.Cascaded);
        var dummyCallback = static (TalkTool _, CancellationToken __) => Task.CompletedTask;
        _ = await talk.Cascaded!.OpenChatAsync(dummyCallback, Ct);
        Assert.Same(dummyCallback, capturedCallback);
    }

    private static (TestOS Os, VoiceClients Clients) CreateClients(
        string topology,
        IReadOnlyList<ILocalRuntime> runtimes,
        RoleMap roles,
        ModelId? pickedHear = null,
        ModelId? pickedSpeak = null,
        ModelId? pickedChat = null,
        IAiCredentials? credentials = null,
        IVoiceActivityDetector? vad = null,
        IChatClient? chatClient = null,
        string? foundryEndpoint = null,
        AzureFoundryProviderFactory? foundryFactory = null)
    {
        StubCatalogNeuron.ConfiguredRoles = roles;
        StubCatalogNeuron.Picked = new Dictionary<ModelRole, ModelId?>
        {
            [ModelRole.Hear] = pickedHear,
            [ModelRole.Speak] = pickedSpeak,
            [ModelRole.Chat] = pickedChat ?? KnownModels.Qwen35.Id,
        };

        var os = TestOS.Local().Register<StubCatalogNeuron>();
        var settings = new Dictionary<string, string?>
        {
            [IntoChatOSNames.TopologyKey] = topology,
        };
        if (foundryEndpoint is not null)
        {
            settings[AIKeys.AzureFoundryEndpoint] = foundryEndpoint;
        }

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var clients = new VoiceClients(
            new TestOsNeuronProxies(os),
            runtimes,
            credentials ?? new FixedAiCredentials(),
            config,
            vad: vad,
            chatFactory: chatClient is null
                ? null
                : (_, _, _) => Task.FromResult<IChatClient?>(chatClient),
            foundryFactory: foundryFactory,
            // Realtime hosts are resolved before the SDK dials them; these facts' hosts resolve to a public address.
            realtimeResolve: static (_, _) => Task.FromResult(new[] { System.Net.IPAddress.Parse("93.184.216.34") }),
            // Unit facts use fake credentials without live cloud HTTP endpoints.
            hearProbe: static (_, _, _, _) => Task.FromResult(new ProbeResult(true, null)));

        return (os, clients);
    }

    [Neuron("ai.models"), StatelessNeuron]
    private sealed class StubCatalogNeuron : Neuron, IModelCatalog
    {
        public static RoleMap ConfiguredRoles { get; set; } = KnownModels.Defaults;
        public static Dictionary<ModelRole, ModelId?> Picked { get; set; } = [];

        public Task<ModelCard[]> List(Abilities need = Abilities.None) => Task.FromResult(KnownModels.All.ToArray());

        public Task<ModelId> Pick(ModelRole role, ModelId? turn = null)
        {
            if (turn is { Value.Length: > 0 } chosen)
            {
                return Task.FromResult(chosen);
            }

            if (Picked.TryGetValue(role, out var id) && id is { Value.Length: > 0 })
            {
                return Task.FromResult(id.Value);
            }

            throw new InvalidOperationException($"No model available for role '{role}'.");
        }

        public Task SetRole(ModelRole role, ModelId model) => Task.CompletedTask;

        public Task<RoleMap> Roles() => Task.FromResult(ConfiguredRoles);

        public Task<ModelAvailability[]> Availability() => Task.FromResult<ModelAvailability[]>([]);

        public Task SaveProviderCredential(string provider, string credentialValue) => Task.CompletedTask;
    }

    private sealed class TestOsNeuronProxies(TestOS os) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);

        public T Get<T>(string key) where T : class
        {
            var slash = key.IndexOf('/');
            var brain = new BrainId(slash > 0 ? key[..slash] : Brain);
            var localKey = slash > 0 ? key[(slash + 1)..] : key;
            var type = typeof(T) == typeof(IModelCatalog) ? "ai.models" : typeof(T).Name;
            return os.Get<T>(new NeuronId(brain, type, localKey));
        }
    }

    private sealed class StubRuntime(
        RuntimeId id,
        ModelCard[] installed,
        ISpeechToTextClient? hearClient = null,
        ITextToSpeechClient? speakClient = null) : ILocalRuntime
    {
        public RuntimeId Id => id;
        public ISpeechToTextClient? HearClient => hearClient;
        public ITextToSpeechClient? SpeakClient => speakClient;

        public Task<RuntimeStatus> Probe(CancellationToken ct)
            => Task.FromResult(new RuntimeStatus(Id, true, "1.0", null));

        public async IAsyncEnumerable<ModelCard> Catalog([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            foreach (var c in installed)
            {
                yield return c;
            }
        }

        public async IAsyncEnumerable<ModelCard> Installed([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            foreach (var c in installed)
            {
                yield return c;
            }
        }

        public async IAsyncEnumerable<InstallProgress> Install(ModelId model, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task Remove(ModelId model, CancellationToken ct) => Task.CompletedTask;

        public IChatClient Chat(ModelId model) => throw new NotSupportedException();

        public ISpeechToTextClient? Hear(ModelId model) => hearClient;

        public ITextToSpeechClient? Speak(ModelId model) => speakClient;
    }

    private sealed class StubHearClient : ISpeechToTextClient
    {
        public Task<SpeechToTextResponse> GetTextAsync(Stream audioSpeechStream, SpeechToTextOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new SpeechToTextResponse("hello"));

        public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(Stream audioSpeechStream, SpeechToTextOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }
    }

    private sealed class StubSpeakClient : ITextToSpeechClient
    {
        public Task<TextToSpeechResponse> GetAudioAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new TextToSpeechResponse([new DataContent(new byte[4], "audio/pcm;rate=24000")]));

        public async IAsyncEnumerable<TextToSpeechResponseUpdate> GetStreamingAudioAsync(string text, TextToSpeechOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }
    }

    private sealed class StubChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "hi")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield return new ChatResponseUpdate(ChatRole.Assistant, "hi");
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }
    }

    private sealed class StubVadDetector(bool ready) : IVoiceActivityDetector
    {
        public bool Ready => ready;

        public IVoiceActivity Open(int sampleRate = 16_000) => new NoopVad();

        private sealed class NoopVad : IVoiceActivity
        {
            public VoiceActivity Push(ReadOnlySpan<byte> pcm16) => new(false, TimeSpan.Zero, []);
            public void Dispose() { }
        }
    }
}
