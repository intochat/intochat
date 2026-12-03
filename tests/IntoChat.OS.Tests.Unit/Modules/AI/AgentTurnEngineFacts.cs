using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Venn;
using IntoChat.OS.Modules.Flutter.Conversations;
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

        Assert.True(await replyStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(6), Ct));
        Assert.Equal("Hello from real turn engine!", replyStream.Current.Signal.Text);
    }

    [Neuron("ai.llm")]
    private sealed class FakeStreamingLlmNeuron : Neuron, ILLM
    {
        public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
            => Task.FromResult(new ModelDescriptor("fake", "fake", "fake", "1", CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported));

        public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new InferenceResult([new AiMessage("assistant", [new AiText("Hello from real turn engine!")])], "stop", null, null, "fake"));

        public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new InferenceUpdate("assistant", [new AiText("Hello from real turn engine!")], "stop", null, null, null, "fake");
            await Task.CompletedTask;
        }

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("Hello from real turn engine!");

        public async IAsyncEnumerable<string> StreamAsync(string prompt, string? systemPrompt = null, ModelSelection? model = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "Hello from ";
            yield return "real turn engine!";
            await Task.CompletedTask;
        }

        public async IAsyncEnumerable<string> StreamTurn(
            string prompt,
            string? systemPrompt = null,
            string[]? toolContracts = null,
            string? conversationKey = null,
            ModelSelection? model = null,
            bool includeOpenAppOperations = false,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "Hello from ";
            yield return "real turn engine!";
            await Task.CompletedTask;
        }

        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult("""{"intent":"reply"}""");
    }
}
