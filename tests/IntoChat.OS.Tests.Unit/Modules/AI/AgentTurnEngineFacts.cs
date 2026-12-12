using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class AgentTurnEngineFacts
{
    private static readonly BrainId OwnerBrain = new("owner-turn-engine");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExecuteTurnStreamsRealReplyAndPublishesTurnSettled()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<MemoryConsolidationNeuron>();
        os.Register<VennSystemOneNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<FakeStreamingLlmNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        await using var settledStream = os.Brain.On<TurnSettled>(ct: Ct).GetAsyncEnumerator(Ct);

        var conv = os.Brain.Get<IConversation>("conversations/main");
        var posted = await conv.PostUserMessage("Hello Ino, summarize my day", clientMessageId: "m-1", ct: Ct);

        var outcome = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/main", "Hello Ino, summarize my day", posted.Id.Value),
            Ct);

        Assert.True(outcome.Succeeded);
        Assert.NotNull(outcome.ReplyMessageId);

        var view = await conv.Read();
        var assistantReplies = view.Entries.OfType<Said>().Where(static s => s.By is not Participant.Human).ToArray();
        Assert.Single(assistantReplies);
        Assert.Equal("Hello from real turn engine!", assistantReplies[0].Text);

        Assert.True(await settledStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Equal("Hello from real turn engine!", settledStream.Current.Signal.Reply);
    }

    [Fact]
    public async Task WatchdogProducesRealReplyWhenRouterIsUnmounted()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<FakeStreamingLlmNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        await using var replyStream = os.Brain.On<AssistantReplyPosted>(ct: Ct).GetAsyncEnumerator(Ct);

        var conv = os.Brain.Get<IConversation>("conversations/watchdog");
        await conv.PostUserMessage("Are you there without ino-router?", clientMessageId: "m-wd", ct: Ct);

        // Advance TestOS virtual clock past the 2s Safe-Mode Watchdog threshold — 0ms wall-clock waiting!
        os.Clock.Advance(TimeSpan.FromSeconds(2));
        await os.Idle();

        Assert.True(await replyStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(6), Ct));
        Assert.Equal("Hello from real turn engine!", replyStream.Current.Signal.Text);
    }

    [Fact]
    public async Task ConversationSayModelPropagatesThroughSignalAndOverridesSeatedModel()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<FakeStreamingLlmNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var conv = os.Brain.Get<IConversation>("conversations/model-prop");
        await conv.Seat("ino", new AgentDefinition
        {
            DisplayName = "Ino",
            Model = new ModelSelection("gpt-5.4"),
            Instructions = "Seated instructions.",
        });

        await using var postedStream = os.Brain.On<UserMessagePosted>(ct: Ct).GetAsyncEnumerator(Ct);
        await conv.Say("Use explicit turn model", model: KnownModels.Sonnet5.Id, messageId: "m-explicit");

        Assert.True(await postedStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3), Ct));
        Assert.Equal(KnownModels.Sonnet5.Id.Value, postedStream.Current.Signal.ModelId);

        FakeStreamingLlmNeuron.LastModel = null;
        var explicitOutcome = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/model-prop", "Use explicit turn model", postedStream.Current.Signal.EntryId.Value, ModelId: postedStream.Current.Signal.ModelId),
            Ct);
        Assert.True(explicitOutcome.Succeeded);
        Assert.Equal(KnownModels.Sonnet5.Id.Value, FakeStreamingLlmNeuron.LastModel?.Model);

        FakeStreamingLlmNeuron.LastModel = null;
        var seatedOutcome = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/model-prop", "Use seated model", "m-seated"),
            Ct);
        Assert.True(seatedOutcome.Succeeded);
        Assert.Equal("gpt-5.4", FakeStreamingLlmNeuron.LastModel?.Model);
    }

    [Fact]
    public async Task ExecuteTurnConfinesSharedRoomAndReportsFailureOutcomeOnException()
    {
        var recordingClient = new CapturingTurnChatClient();
        var collection = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System);
        collection.AddOptions<AIOptions>();
        collection.AddSingleton<IAiCredentials>(new FixedAiCredentials());
        collection.AddSingleton<ModelCatalog>();
        collection.AddSingleton<IChatClient>(recordingClient);

        TestOS? osRef = null;
        var compiled = new IntoChat.OS.Host.Kernel.CompiledTypes([typeof(IConversation).Assembly, typeof(IntoChat.OS.Modules.Apps.IFiles).Assembly]);
        var observer = new StubObserver(compiled.Entries);
        collection.AddSingleton<DigitalBrain.Runtime.Http.Surface.NeuronSurface>(_ =>
            new DigitalBrain.Runtime.Http.Surface.NeuronSurface(
                osRef!.Proxies,
                observer,
                new IntoChat.OS.Host.Kernel.NeuronTypeSearch(observer, [], null),
                callers: new EdgeCallerAmbient(osRef!.Edge)));
        collection.AddSingleton(_ => osRef!.Edge);
        collection.AddSingleton(_ => osRef!.Proxies);
        var services = collection.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        osRef = os;
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<AgentTurnEngineNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var shared = os.Brain.Get<IConversation>("conversations/shared-confined");
        await shared.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, "Team Room");
        await shared.Seat("ino", new AgentDefinition
        {
            DisplayName = "Ino",
            Instructions = "Confined test agent.",
            Contracts = ["IntoChat.OS.Modules.Apps.IFiles", typeof(IConversation).FullName!],
            Contexts = ["context/user.profile"],
            IncludeComponentOperations = true,
            MemoryScopeKey = "memory/bots/private",
        });

        var ok = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/shared-confined", "@ino hello", "m-shared"),
            Ct);
        Assert.True(ok.Succeeded);
        Assert.NotNull(recordingClient.LastToolNames);
        Assert.DoesNotContain(recordingClient.LastToolNames!, static t => t.StartsWith("files_", StringComparison.Ordinal));
        Assert.Contains(recordingClient.LastToolNames!, static t => t.StartsWith("conversation_", StringComparison.Ordinal));

        recordingClient.ThrowOnStream = true;
        try
        {
            var failed = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
                new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/shared-confined", "@ino fail", "m-fail"),
                Ct);
            Assert.False(failed.Succeeded);
            Assert.Contains("Simulated LLM failure", failed.Error, StringComparison.Ordinal);
        }
        finally
        {
            recordingClient.ThrowOnStream = false;
        }
    }

    [Fact]
    public async Task SecurityPostureInterruptBlocksAgentTurnEngineAndStreamedReplyPreservesModelId()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<AgentContextNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<FakeStreamingLlmNeuron>();

        var posture = os.Get<IAgentContext>(new NeuronId(OwnerBrain, "agent-context", SecurityPosture.Key));
        using (os.Edge.Enter(os.Edge.Kernel(OwnerBrain)))
        {
            await posture.Set(new ContextEntry(SecurityPosture.StopEntry, SecurityPosture.StopText, [], [ContextTags.Interrupt]));
        }

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var paused = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", "conversations/posture-test", "Hello while paused", ModelId: "gpt-5.4"),
            Ct);
        Assert.False(paused.Succeeded);
        Assert.Contains("security.posture", paused.Error, StringComparison.Ordinal);

        using (os.Edge.Enter(os.Edge.Kernel(OwnerBrain)))
        {
            await posture.Remove(SecurityPosture.StopEntry);
        }

        var resumed = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", "conversations/posture-test", "Hello after resume", ModelId: "gpt-5.4"),
            Ct);
        Assert.True(resumed.Succeeded);

        var view = await os.Brain.Get<IConversation>("conversations/posture-test").Read();
        var assistantSaid = Assert.Single(view.Entries.OfType<Said>(), static s => s.By is Participant.Assistant);
        Assert.Equal("gpt-5.4", assistantSaid.Model?.Value);
    }

    [Fact]
    public async Task ATurnWithNoStampedPersonAndNoOwnerIsRefused()
    {
        EdgeAuthority? capturedEdge = null;
        var collection = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .AddSingleton(_ => capturedEdge ?? throw new InvalidOperationException("EdgeAuthority not yet captured."));
        collection.AddOptions<AIOptions>();
        collection.AddSingleton<ModelCatalog>();
        collection.AddSingleton<IChatClient, NeverCalledChatClient>();
        var services = collection.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        capturedEdge = os.Edge;
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<FakeStreamingLlmNeuron>();

        // A kernel caller carries no person, and no IIdentityClient is bound, so no owner stamp resolves either.
        using var kernel = os.Edge.Enter(os.Edge.Kernel(OwnerBrain));
        Assert.Null(os.Edge.Current?.For);

        var outcome = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/no-person", "Hello without a person", "m-no-person"),
            Ct);

        Assert.False(outcome.Succeeded);
        Assert.Contains("No person is behind this turn", outcome.Error, StringComparison.Ordinal);
        Assert.NotNull(outcome.ReplyMessageId);

        var view = await os.Brain.Get<IConversation>("conversations/no-person").Read();
        Assert.DoesNotContain(view.Entries.OfType<Said>(), static s => s.By is Participant.Human);
    }

    [Fact]
    public async Task ATurnCarryingAKernelStampedAuthorIsNotRefused()
    {
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<FakeStreamingLlmNeuron>();

        // A kernel caller carries no person and no IIdentityClient is bound, so only the routed author can supply one.
        using var kernel = os.Edge.Enter(os.Edge.Kernel(OwnerBrain));
        Assert.Null(os.Edge.Current?.For);

        var outcome = await os.Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
            new AgentTurnRequest("ino", $"{OwnerBrain.Value}/conversations/stamped-author", "Hello from the routed author", "m-stamped", OriginPersonAccount: "ada"),
            Ct);

        Assert.True(outcome.Succeeded);
        Assert.Null(outcome.Error);
        var view = await os.Brain.Get<IConversation>("conversations/stamped-author").Read();
        Assert.Single(view.Entries.OfType<Said>(), static s => s.By is Participant.Assistant);
    }

    [Neuron("ai.llm")]
    private sealed class FakeStreamingLlmNeuron : Neuron, ILLM
    {
        public static ModelSelection? LastModel { get; set; }
        public static bool ThrowOnStream { get; set; }

        public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
            => Task.FromResult(new ModelDescriptor("fake", "fake", "fake", "1", CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported));

        public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
        {
            LastModel = request.Model;
            if (ThrowOnStream)
            {
                throw new InvalidOperationException("Simulated LLM failure");
            }
            return Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText("Hello from real turn engine!")])], "stop", null, null, request.Model?.Model ?? "fake"));
        }

        public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastModel = request.Model;
            if (ThrowOnStream)
            {
                throw new InvalidOperationException("Simulated LLM failure");
            }
            yield return new InferenceUpdate("assistant", [new AiText("Hello from ")], null, null, null, null, request.Model?.Model ?? "fake");
            yield return new InferenceUpdate("assistant", [new AiText("real turn engine!")], "stop", null, null, null, request.Model?.Model ?? "fake");
            await Task.CompletedTask;
        }

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("Hello from real turn engine!");

        public async IAsyncEnumerable<string> StreamAsync(string prompt, string? systemPrompt = null, ModelSelection? model = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastModel = model;
            yield return "Hello from ";
            yield return "real turn engine!";
            await Task.CompletedTask;
        }

        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("""{"intent":"reply"}""");
    }

    private sealed class CapturingTurnChatClient : IChatClient
    {
        public string[]? LastToolNames { get; private set; }
        public bool ThrowOnStream { get; set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastToolNames = [.. (options?.Tools ?? []).Select(static t => t.Name)];
            if (ThrowOnStream)
            {
                throw new InvalidOperationException("Simulated LLM failure");
            }
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Hello from real turn engine!")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastToolNames = [.. (options?.Tools ?? []).Select(static t => t.Name)];
            if (ThrowOnStream)
            {
                throw new InvalidOperationException("Simulated LLM failure");
            }
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Hello from real turn engine!");
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private sealed class EdgeCallerAmbient(EdgeAuthority edge) : DigitalBrain.Access.ICallerAmbient
    {
        public Caller? Current => edge.Current;
    }

    private sealed class StubObserver(DigitalBrain.Kernel.BrainType[] types) : DigitalBrain.Kernel.IBrainObserver
    {
        public IAsyncEnumerable<DigitalBrain.Kernel.BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class
            => AsyncEnumerable.Empty<DigitalBrain.Kernel.BrainInstance>();
        public IAsyncEnumerable<DigitalBrain.Kernel.BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<DigitalBrain.Kernel.BrainInstance>();
        public Task<DigitalBrain.Kernel.BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<DigitalBrain.Kernel.ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<DigitalBrain.Kernel.ObservedWire[]>([]);
        public IAsyncEnumerable<DigitalBrain.Kernel.SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<DigitalBrain.Kernel.SignalDelivery>();
        public Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<System.Text.Json.JsonElement?>(null);
    }

    // Only the turn-loop gate is needed here: the refusal must keep the turn from ever reaching a model call.
    private sealed class NeverCalledChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The refusal must happen before any model call.");

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
