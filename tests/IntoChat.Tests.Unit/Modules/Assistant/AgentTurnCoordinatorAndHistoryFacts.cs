using System.Text.Json;
using IntoChat.Neurons;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Software.Assistant.Internal.Sessions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Orleans;
using Polly;
using Polly.Retry;

namespace IntoChat.Tests.Unit.Modules.Assistant;

public sealed class AgentTurnCoordinatorAndHistoryFacts
{
    [Fact]
    public void ComputeHistoryFingerprint_ChangesWhenEarlierMessageIsEditedOrDeleted()
    {
        var original = new[]
        {
            new ChatTurnMessage("user", "Owner", "Hello"),
            new ChatTurnMessage("assistant", "Ino", "Hi there"),
            new ChatTurnMessage("user", "Owner", "Follow-up"),
        };
        var edited = new[]
        {
            new ChatTurnMessage("user", "Owner", "Hello edited"),
            new ChatTurnMessage("assistant", "Ino", "Hi there"),
            new ChatTurnMessage("user", "Owner", "Follow-up"),
        };
        var deleted = new[]
        {
            new ChatTurnMessage("user", "Owner", "Hello"),
            new ChatTurnMessage("user", "Owner", "Follow-up"),
        };

        var fpOriginal = TurnPipeline.ComputeHistoryFingerprint(original, "Follow-up");
        var fpEdited = TurnPipeline.ComputeHistoryFingerprint(edited, "Follow-up");
        var fpDeleted = TurnPipeline.ComputeHistoryFingerprint(deleted, "Follow-up");
        var fpEmpty = TurnPipeline.ComputeHistoryFingerprint([], "Hello");
        var fpSingleTurn = TurnPipeline.ComputeHistoryFingerprint([new ChatTurnMessage("user", "Owner", "Hello")], "Hello");

        Assert.NotEmpty(fpOriginal);
        Assert.NotEqual(fpOriginal, fpEdited);
        Assert.NotEqual(fpOriginal, fpDeleted);
        Assert.Equal(TurnPipeline.EmptyHistoryFingerprint, fpEmpty);
        Assert.Equal(TurnPipeline.EmptyHistoryFingerprint, fpSingleTurn);
        Assert.NotEqual(fpOriginal, fpEmpty);
    }

    [Fact]
    public async Task PollyResilienceChatClient_StreamingTokensAfterFirstSurviveShortTtftTimeout()
    {
        var pipeline = new ResiliencePipelineBuilder()
            .AddTimeout(TimeSpan.FromMilliseconds(60))
            .Build();

        var inner = new DelayedStreamingChatClient(["first", "second", "third"], delayBetweenTokens: TimeSpan.FromMilliseconds(100));
        using var client = new PollyResilienceChatClient(inner, pipeline);

        var received = new List<string>();
        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                received.Add(update.Text);
            }
        }

        Assert.Equal(["first", "second", "third"], received);
    }

    [Fact]
    public async Task PollyResilienceChatClient_RetriesFailureBeforeFirstStreamingToken()
    {
        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = 2,
                Delay = TimeSpan.FromMilliseconds(5),
                ShouldHandle = new PredicateBuilder().Handle<HttpRequestException>(),
            })
            .Build();

        var inner = new FailOnceThenStreamChatClient(["recovered"]);
        using var client = new PollyResilienceChatClient(inner, pipeline);

        var received = new List<string>();
        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "hi")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                received.Add(update.Text);
            }
        }

        Assert.Equal(2, inner.Attempts);
        Assert.Equal(["recovered"], received);
    }

    [Fact]
    public async Task OrleansChatHistoryProvider_PersistsFromStateBag_EvenWhenCallerTokenIsCancelled()
    {
        BrainId? savedBrain = null;
        string? savedKey = null;
        string? savedJson = null;
        var persistCallCount = 0;
        var savedTokenWasCancelled = true;

        var provider = new OrleansChatHistoryProvider(
            maxMessages: 20,
            persistSessionJson: (brain, key, json, ct) =>
            {
                persistCallCount++;
                savedBrain = brain;
                savedKey = key;
                savedJson = json;
                savedTokenWasCancelled = ct.IsCancellationRequested;
                return Task.CompletedTask;
            });

        using var callerCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var chatClient = new StubChatClient("partial reply", onResponse: () => callerCts.Cancel());
        var agent = new ChatClientAgent(chatClient, new ChatClientAgentOptions
        {
            Name = "Ino",
            ChatHistoryProvider = provider,
        });

        var session = await agent.CreateSessionAsync(TestContext.Current.CancellationToken);
        var brain = new BrainId("brain-test");
        OrleansChatHistoryProvider.BindSessionTarget(session, brain, "assistant:c-1", "fp-1");

        _ = await agent.RunAsync("hi", session, cancellationToken: callerCts.Token);

        Assert.True(callerCts.IsCancellationRequested);
        Assert.Equal(1, persistCallCount);
        Assert.Equal(brain, savedBrain);
        Assert.Equal("assistant:c-1", savedKey);
        Assert.False(string.IsNullOrWhiteSpace(savedJson));
        Assert.False(savedTokenWasCancelled);
        using var doc = JsonDocument.Parse(savedJson!);
        var rawJson = doc.RootElement.GetRawText();
        Assert.Contains("hi", rawJson, StringComparison.Ordinal);
        Assert.Contains("partial reply", rawJson, StringComparison.Ordinal);
        Assert.True(OrleansChatHistoryProvider.TryGetHistoryFingerprint(session, out var fp));
        Assert.Equal("fp-1", fp);
    }

    [Fact]
    public async Task OrleansAgentTurnDispatcher_RoutesDispatchAndCancelToConversationCoordinator()
    {
        var fakeCoord = new RecordingCoordinator();
        var proxies = new FakeNeuronProxies(fakeCoord);
        var dispatcher = new OrleansAgentTurnDispatcher(grains: null!, neuronProxies: proxies);

        var brain = new BrainId("brain-1");
        var req = new AgentTurnRequested(
            ConversationId: "conv-42",
            UserEntryId: "entry-1",
            AgentHandle: "assistant",
            Prompt: "hello",
            Authority: AgentTurnAuthority.OwnerTrusted());

        await dispatcher.DispatchAsync(brain, req, [], TestContext.Current.CancellationToken);
        await dispatcher.CancelAsync(brain, new AgentTurnCancelled("conv-42", "run-99"), TestContext.Current.CancellationToken);

        Assert.Equal(new NeuronId(brain, IAgentTurnCoordinator.TypeName, "conv-42"), proxies.LastId);
        Assert.Equal(1, fakeCoord.DispatchCount);
        Assert.Equal("run-99", fakeCoord.LastCancelledRunId);
    }

    private sealed class RecordingCoordinator : IAgentTurnCoordinator
    {
        public int DispatchCount { get; private set; }
        public string? LastCancelledRunId { get; private set; }

        public Task DispatchAsync(AgentTurnRequested turn, ChatTurnMessage[] history, CancellationToken ct = default)
        {
            DispatchCount++;
            return Task.CompletedTask;
        }

        public Task CancelAsync(string? runId = null, CancellationToken ct = default)
        {
            LastCancelledRunId = runId;
            return Task.CompletedTask;
        }

        public Task Fire(Impulse<Signal> impulse) => Task.CompletedTask;

        public async IAsyncEnumerable<Impulse<Signal>> Propagate(
            Impulse<Signal> impulse,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public Task Connect(SynapseEdge edge, CancellationToken ct = default) => Task.CompletedTask;

        public Task Disconnect(SynapseId id, CancellationToken ct = default) => Task.CompletedTask;

        public ValueTask<SynapseEdge[]> Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());

        public Task Reinforce(CauseId cause, DigitalBrain.Outcome outcome, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeNeuronProxies(IAgentTurnCoordinator coordinator) : INeuronProxies
    {
        public NeuronId LastId { get; private set; }

        T INeuronProxies.Get<T>(NeuronId id)
        {
            LastId = id;
            return (T)(object)coordinator;
        }

        T INeuronProxies.Get<T>(string id)
            => throw new NotSupportedException();
    }

    private sealed class StubChatClient(string reply, Action? onResponse = null) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            onResponse?.Invoke();
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, reply);
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private sealed class DelayedStreamingChatClient(string[] tokens, TimeSpan delayBetweenTokens) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(tokens))));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            for (var i = 0; i < tokens.Length; i++)
            {
                if (i > 0)
                {
                    await Task.Delay(delayBetweenTokens, cancellationToken);
                }

                yield return new ChatResponseUpdate(ChatRole.Assistant, tokens[i]);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private sealed class FailOnceThenStreamChatClient(string[] tokens) : IChatClient
    {
        public int Attempts { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(tokens))));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Attempts++;
            if (Attempts == 1)
            {
                throw new HttpRequestException("transient network failure");
            }

            foreach (var token in tokens)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, token);
                await Task.CompletedTask;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
