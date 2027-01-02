using IntoChat.Testing;
using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Capabilities;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Context;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Software.Assistant.Internal.Provisioning;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Software.Assistant.Specs;

[Collection(SparkStateFile.Name)]
public sealed class ModelFabricAndSparkRoutingFacts
{
    [Fact]
    public async Task SparkDiscoveryParsesModelsAndClusterHealthWithPrivateNetworkClient()
    {
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/v1/models", StringComparison.Ordinal))
            {
                return JsonResponse("""{"data":[{"id":"deepseek-v4-flash"},{"id":"muse-glimmer-1.5-uncensored"},{"id":"flux-schnell"}]}""");
            }

            if (req.RequestUri!.AbsolutePath.EndsWith("/cluster/health", StringComparison.Ordinal))
            {
                return JsonResponse("""{"summary":"2x PGX · 242 GiB UMA · TP=2 ready"}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = Egress.InvokerClient(handler, disposeHandler: false);
        var clock = new FixedClock(new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero));
        var opts = Options.Create(new AssistantOptions
        {
            IntoChatEndpoint = new Uri("http://192.168.50.38:8000/v1"),
            PreferPrivateIntoChatServer = true,
        });
        var discovery = new IntoChatClusterDiscovery(new IntoChatInferenceHttpClient(http), clock, TestSovereignHome.Temporary(), opts);

        var snap = await discovery.DiscoverAsync(ct: TestContext.Current.CancellationToken);

        Assert.True(snap.IsReachable);
        Assert.Equal("2x PGX · 242 GiB UMA · TP=2 ready", snap.ClusterSummary);
        Assert.Contains("deepseek-v4-flash", snap.DiscoveredModelIds);
        Assert.Contains("muse-glimmer-1.5-uncensored", snap.DiscoveredModelIds);
        Assert.Contains(snap.Modes, static m => m.ModeId == "intochat/uncensored" && m.IsUncensored);
        Assert.Contains(snap.Modes, static m => m.Modality == AiModality.ImageGen && m.ModelId == "flux-schnell");
    }

    [Theory]
    [InlineData("""{"summary":"DeepSeek loaded","states":{"deepseek-v4-flash":"loaded"}}""", false, ClusterState.Ready, "DeepSeek loaded")]
    [InlineData("""{"summary":"DeepSeek starting","states":{"deepseek-v4-flash":"starting"},"backends":{"deepseek-v4-flash":false}}""", false, ClusterState.Starting, "DeepSeek starting")]
    [InlineData("""{"summary":"DeepSeek down","states":{"deepseek-v4-flash":"down","personaplex-7b":"loaded"}}""", false, ClusterState.CannotAnswer, "DeepSeek down")]
    [InlineData(null, true, ClusterState.CannotAnswer, null)]
    [InlineData("""{"summary":"an older gateway","backends":{"deepseek-v4-flash":true}}""", false, ClusterState.Ready, "an older gateway")]
    [InlineData("""{"summary":"an older gateway","backends":{"deepseek-v4-flash":false}}""", false, ClusterState.CannotAnswer, "an older gateway")]
    [InlineData(null, false, ClusterState.Ready, "IntoChat Spark (cluster.example.test:443) · 1 model(s)")]
    public async Task TheRouterSnapshotSaysWhetherThePickedClusterCanAnswer(string? health, bool silent, ClusterState state, string? summary)
    {
        await using var world = new AssistantWorld { ClusterModels = ["deepseek-v4-flash"], ClusterHealth = health, ClusterIsSilent = silent };
        await world.BootAsync();

        var router = await world.Models.ReadRouterAsync(TestContext.Current.CancellationToken);

        Assert.Equal((state, summary), (router.ClusterState, router.ClusterSummary));
    }

    [Fact]
    public async Task TheRouterSnapshotSaysThatNoClusterIsSetUp()
    {
        await using var world = new AssistantWorld();
        await world.BootAsync();

        var router = await world.Models.ReadRouterAsync(TestContext.Current.CancellationToken);

        Assert.Equal((ClusterState.NotSetUp, null), (router.ClusterState, router.ClusterSummary));
    }

    [Fact]
    public async Task UncensoredRouteBlockedByEnterprisePolicyWhenDisallowed()
    {
        var opts = Options.Create(new AssistantOptions
        {
            IntoChatEndpoint = new Uri("http://192.168.50.38:8000/v1"),
            EnterprisePolicy = new AiEnterprisePolicy
            {
                Enabled = true,
                DisallowUncensoredModels = true,
            },
        });

        var factory = new SmartRoutingChatClientFactory(
            new OpenRouterHttpClient(null!),
            new AnthropicHttpClient(null!),
            new OpenAiHttpClient(null!),
            new GoogleGeminiHttpClient(null!),
            new CloudProHttpClient(null!),
            new OllamaHttpClient(null!),
            options: opts,
            intoChat: new IntoChatInferenceHttpClient(null!));

        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await factory.CreateAsync(new BrainId("owner"), ModelRole.Medium, new ModelId("intochat/uncensored"), ct));
    }

    [Fact]
    public async Task ResumableCasDownloaderMapsHuggingFace401ToActionableGuidance()
    {
        var handler = new StubHttpHandler(static _ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var http = Egress.InvokerClient(handler, disposeHandler: false);
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ic-hf-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var opts = Options.Create(new AssistantOptions { ModelCacheDirectory = tempRoot });
            var downloader = new ResumableCasDownloader(new ArtifactDownloadHttpClient(http), TestSovereignHome.At(tempRoot), options: opts);
            var manifest = new ModelManifest(
                Id: new("personaplex-test"),
                DisplayName: "PersonaPlex 7B",
                PreferredRuntime: IntoChat.Sdk.AI.Devices.RuntimeId.Cloud,
                Abilities: ModelAbilities.Talk,
                LicenseSpdx: "NVIDIA",
                Zone: DistributionZone.PostInstallVerified,
                MinReliableContextTokens: 8192,
                MaxContextTokens: 8192,
                MinVramOrUnifiedBytes: 0,
                Artifacts:
                [
                    new(
                        "model.safetensors",
                        new Uri("https://huggingface.co/nvidia/personaplex-7b-v1/resolve/deadbeef/model.safetensors"),
                        1024,
                        new string('a', 64)),
                ]);

            var ct = TestContext.Current.CancellationToken;
            var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
                downloader.DownloadAndVerifyManifestAsync(manifest, knownETag: null, new NullProgressSink(), ct));
            Assert.Contains("huggingface_auth_required", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task LiveBrainContextProviderInjectsAvailableModesSummaryIntoStateBag()
    {
        var provider = new LiveBrainContextProvider(neuronProxies: null);
        var agent = new ChatClientAgent(new ScriptedChatClient(new ChatResponseUpdate(ChatRole.Assistant, "ok")), new ChatClientAgentOptions
        {
            Name = "Ino",
            AIContextProviders = [provider],
        });
        var ct = TestContext.Current.CancellationToken;
        var session = await agent.CreateSessionAsync(ct);
        LiveBrainContextProvider.BindTurnContext(
            session,
            new BrainId("owner"),
            "ino",
            "Auto · IntoChat Spark deepseek-v4-flash",
            "(2x PGX · 242 GiB UMA) DeepSeek V4 Flash [Chat: deepseek-v4-flash]; Live Voice-to-Voice [VoiceToVoice: nvidia/personaplex-7b-v1]");

        var capturedText = new StringBuilder();
        var dummyChat = new CapturingChatClient(capturedText);
        var runAgent = new ChatClientAgent(dummyChat, new ChatClientAgentOptions
        {
            Name = "Ino",
            AIContextProviders = [provider],
        });

        _ = await runAgent.RunAsync("What models do you have?", session, cancellationToken: ct);

        var combined = capturedText.ToString();
        Assert.Contains("deepseek-v4-flash", combined, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("personaplex-7b-v1", combined, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OllamaDiscoveryPopulatesDeclaredCapabilitiesFromApiShow()
    {
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/api/tags", StringComparison.Ordinal))
            {
                return JsonResponse("""
                {
                  "models": [
                    {"name":"bge-m3:latest","digest":"sha256:embed1","size":1200000000,"details":{"parameter_size":"567M"}},
                    {"name":"qwen3:8b","digest":"sha256:chat1","size":5200000000,"details":{"parameter_size":"8B"}}
                  ]
                }
                """);
            }

            if (req.RequestUri!.AbsolutePath.EndsWith("/api/show", StringComparison.Ordinal))
            {
                var body = req.Content is null ? string.Empty : req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                return body.Contains("bge-m3", StringComparison.Ordinal)
                    ? JsonResponse("""{"capabilities":["embedding"]}""")
                    : JsonResponse("""{"capabilities":["completion","tools","thinking"]}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = Egress.InvokerClient(handler, disposeHandler: false);
        var clock = new FixedClock(new DateTimeOffset(2027, 1, 1, 8, 5, 0, TimeSpan.Zero));
        var discovery = new LocalInferenceDiscovery(
            new OllamaHttpClient(http),
            new LocalLlamaCppRuntime(new LocalLlamaCppHttpClient(http), TestSovereignHome.Temporary()),
            clock,
            Options.Create(new AssistantOptions { OllamaEndpoint = new Uri("http://localhost:11434/") }));

        var snap = await discovery.DiscoverAsync(forceRefresh: true, ct: TestContext.Current.CancellationToken);

        Assert.True(snap.Ollama.IsAvailable);
        var embed = Assert.Single(snap.Ollama.Models, static m => m.DisplayName == "bge-m3:latest");
        Assert.True(embed.HasCapability("embedding"));
        Assert.False(embed.HasCapability("completion"));

        var chat = Assert.Single(snap.Ollama.Models, static m => m.DisplayName == "qwen3:8b");
        Assert.True(chat.HasCapability("completion"));
        Assert.True(chat.HasCapability("thinking"));
    }

    [Fact]
    public async Task SparkDiscoveryParsesTypedCapabilitiesAndVoiceWsUrl()
    {
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/v1/models", StringComparison.Ordinal))
            {
                return JsonResponse("""
                {
                  "voice_ws_url": "ws://192.168.50.38:8000/v1/voice/ws",
                  "data": [
                    {"id":"deepseek-v4-flash","capabilities":["chat","tools","reasoning"]},
                    {"id":"nvidia/personaplex-7b-v1","capabilities":["voice_to_voice","audio_in","audio_out"],"voice_ws_url":"ws://192.168.50.38:8000/v1/voice/ws"}
                  ]
                }
                """);
            }

            if (req.RequestUri!.AbsolutePath.EndsWith("/cluster/health", StringComparison.Ordinal))
            {
                return JsonResponse("""{"summary":"2x PGX Spark · 4/4 ready","voice_ws_url":"ws://192.168.50.38:8000/v1/voice/ws"}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = Egress.InvokerClient(handler, disposeHandler: false);
        var clock = new FixedClock(new DateTimeOffset(2027, 1, 1, 8, 10, 0, TimeSpan.Zero));
        var discovery = new IntoChatClusterDiscovery(
            new IntoChatInferenceHttpClient(http),
            clock,
            TestSovereignHome.Temporary(),
            Options.Create(new AssistantOptions { IntoChatEndpoint = new Uri("http://192.168.50.38:8000/v1") }));

        var snap = await discovery.DiscoverAsync(forceRefresh: true, ct: TestContext.Current.CancellationToken);

        Assert.True(snap.IsReachable);
        Assert.Equal(new Uri("ws://192.168.50.38:8000/v1/voice/ws"), snap.VoiceWsUrl);
        Assert.NotNull(snap.ModelCapabilities);
        Assert.Contains("reasoning", snap.ModelCapabilities!["deepseek-v4-flash"]);
        Assert.Contains(snap.Modes, static m => m.Modality == AiModality.VoiceToVoice && m.ModeId == "voice.talk");
    }

    [Fact]
    public void SparkClusterStoreKeepsEndpointAndVoiceWsUriInTheHomeItIsGiven()
    {
        var home = TestSovereignHome.Temporary().RootPath;
        try
        {
            var ep = new Uri("http://192.168.50.38:8000/v1");
            var ws = new Uri("ws://192.168.50.38:8000/v1/voice/ws");
            SparkClusterStore.Save(home, ep, ws, new FixedClock(new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero)));

            Assert.True(File.Exists(Path.Combine(home, "spark-cluster.json")));
            var loaded = SparkClusterStore.TryRead(home);
            Assert.NotNull(loaded);
            Assert.Equal("http://192.168.50.38:8000/v1", loaded!.Endpoint);
            Assert.Equal("ws://192.168.50.38:8000/v1/voice/ws", loaded.VoiceWsUrl);
            Assert.Equal(ep, SparkClusterStore.TryResolveStoredEndpoint(home));
            Assert.Equal(ws, SparkClusterStore.TryResolveVoiceWsUri(home));
            Assert.Null(SparkClusterStore.TryRead(TestSovereignHome.Temporary().RootPath));
        }
        finally
        {
            if (Directory.Exists(home))
            {
                Directory.Delete(home, recursive: true);
            }
        }
    }

    [Fact]
    public void ReasoningSseAdapterHandlerTranslatesDeltaReasoningIntoThinkTags()
    {
        var inReasoning = false;
        var c1 = ReasoningSseAdapterHandler.TransformLine(
            """data: {"choices":[{"index":0,"delta":{"reasoning":"Step 1"}}]}""",
            ref inReasoning);
        Assert.True(inReasoning);
        Assert.Contains("<think>Step 1", c1, StringComparison.Ordinal);

        var c2 = ReasoningSseAdapterHandler.TransformLine(
            """data: {"choices":[{"index":0,"delta":{"reasoning":" Step 2"}}]}""",
            ref inReasoning);
        Assert.True(inReasoning);
        Assert.Contains("\"content\":\" Step 2\"", c2, StringComparison.Ordinal);

        var c3 = ReasoningSseAdapterHandler.TransformLine(
            """data: {"choices":[{"index":0,"delta":{"content":"Final answer"}}]}""",
            ref inReasoning);
        Assert.False(inReasoning);
        Assert.Contains("</think>Final answer", c3, StringComparison.Ordinal);
    }

    [Fact]
    public void CapabilityIndexIncludesGenerateImageAndScoresLogoRequestsAboveThreshold()
    {
        var all = CapabilityIndex.ScoreInMemory(
            [
                new CapabilityDescriptor("generate_image", CapabilityKind.Tool, "Generate Image", "Generate an image, logo, or illustration.", ["image", "generate", "logo", "draw", "picture", "art", "illustration", "icon", "flux"], ["Generate a logo for IntoChat"]),
                new CapabilityDescriptor("models_active", CapabilityKind.Tool, "Active AI Model", "Get active model", ["model", "provider"], []),
            ],
            "generate logo of intochat",
            top: 4,
            minScore: CapabilityRoutingContextProvider.MinSimilarityThreshold);

        Assert.NotEmpty(all);
        Assert.Equal("generate_image", all[0].Capability.Id);
    }

    private static HttpResponseMessage JsonResponse(string json)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    private sealed class NullProgressSink : IModelDownloadProgressSink
    {
        public ValueTask OnProgressAsync(long bytesReceived, long totalBytes, string? etag, long speedBytesPerSec, int? etaSeconds, CancellationToken ct)
            => ValueTask.CompletedTask;

        public ValueTask OnVerifyingAsync(long totalBytes, string? etag, CancellationToken ct)
            => ValueTask.CompletedTask;
    }

    private sealed class CapturingChatClient(StringBuilder captured) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrWhiteSpace(options?.Instructions))
            {
                captured.AppendLine(options.Instructions);
            }

            foreach (var msg in messages)
            {
                captured.AppendLine(msg.Text);
            }

            return Task.FromResult(new ChatResponse([new ChatMessage(ChatRole.Assistant, "ready")]));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrWhiteSpace(options?.Instructions))
            {
                captured.AppendLine(options.Instructions);
            }

            foreach (var msg in messages)
            {
                captured.AppendLine(msg.Text);
            }

            await Task.CompletedTask;
            yield return new ChatResponseUpdate(ChatRole.Assistant, "ready");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
