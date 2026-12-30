using System.ClientModel;
using System.Net;
using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Memory;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Providers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Software.Assistant.Specs;

public sealed class TurnErrorClassificationFacts
{
    [Theory]
    [InlineData(401, AgentTurnErrorCodes.ProviderAuthFailed)]
    [InlineData(403, AgentTurnErrorCodes.ProviderAuthFailed)]
    [InlineData(402, AgentTurnErrorCodes.ProviderBillingLimit)]
    [InlineData(429, AgentTurnErrorCodes.ProviderRateLimited)]
    [InlineData(503, AgentTurnErrorCodes.ProviderUnavailable)]
    public async Task ExecuteTurnAsync_ClassifiesHttpStatusFailures(int statusCode, string expectedCode)
    {
        var ct = TestContext.Current.CancellationToken;
        var rawDetail = $"HTTP {statusCode} upstream provider failure";
        var sink = new RecordingTurnSink();
        var pipeline = CreatePipeline(new ThrowingChatClient(new ClientResultException(rawDetail, response: null) { }, statusCode));

        var req = CreateRequest();
        if (statusCode == 402)
        {
            var result = await pipeline.ExecuteTurnAsync(
                new BrainId("local"),
                getDecisionGate: static () => new AllowAllDecisionGate(),
                getMemory: static () => throw new InvalidOperationException("Not called"),
                req,
                [],
                sink,
                ct: ct);
            Assert.False(result.Succeeded);
        }
        else
        {
            await Assert.ThrowsAnyAsync<ClientResultException>(() => pipeline.ExecuteTurnAsync(
                new BrainId("local"),
                getDecisionGate: static () => new AllowAllDecisionGate(),
                getMemory: static () => throw new InvalidOperationException("Not called"),
                req,
                [],
                sink,
                ct: ct));
        }

        Assert.NotNull(sink.LastFailure);
        Assert.Equal(expectedCode, sink.LastFailure!.Code);
        Assert.False(string.IsNullOrWhiteSpace(sink.LastFailure.UserMessage));
        Assert.Contains(rawDetail, sink.LastFailure.TechnicalDetail ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecuteTurnAsync_ClassifiesNoProviderConfiguredException()
    {
        var ct = TestContext.Current.CancellationToken;
        var sink = new RecordingTurnSink();
        var pipeline = CreatePipeline(factoryThrows: new NoProviderConfiguredException());

        var result = await pipeline.ExecuteTurnAsync(
            new BrainId("local"),
            getDecisionGate: static () => new AllowAllDecisionGate(),
            getMemory: static () => throw new InvalidOperationException("Not called"),
            CreateRequest(),
            [],
            sink,
            ct: ct);

        Assert.Equal(AgentTurnErrorCodes.NoProviderConfigured, result.Error);
        Assert.NotNull(sink.LastFailure);
        Assert.Equal(AgentTurnErrorCodes.NoProviderConfigured, sink.LastFailure!.Code);
        Assert.Contains("Settings", sink.LastFailure.UserMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExecuteTurnAsync_ClassifiesTimeoutAndNetworkAndUnknownExceptions()
    {
        var ct = TestContext.Current.CancellationToken;

        // Timeout
        var timeoutSink = new RecordingTurnSink();
        var timeoutPipeline = CreatePipeline(new ThrowingChatClient(new TimeoutException("Provider timed out after 120s")));
        await Assert.ThrowsAsync<TimeoutException>(() => timeoutPipeline.ExecuteTurnAsync(
            new BrainId("local"),
            static () => new AllowAllDecisionGate(),
            static () => throw new InvalidOperationException("Not called"),
            CreateRequest(),
            [],
            timeoutSink,
            ct: ct));
        Assert.Equal(AgentTurnErrorCodes.TurnTimedOut, timeoutSink.LastFailure?.Code);
        Assert.DoesNotContain("Nothing changed", timeoutSink.LastFailure?.UserMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        // Network error
        var netSink = new RecordingTurnSink();
        var netPipeline = CreatePipeline(new ThrowingChatClient(new HttpRequestException("DNS resolution failed")));
        await Assert.ThrowsAsync<HttpRequestException>(() => netPipeline.ExecuteTurnAsync(
            new BrainId("local"),
            static () => new AllowAllDecisionGate(),
            static () => throw new InvalidOperationException("Not called"),
            CreateRequest(),
            [],
            netSink,
            ct: ct));
        Assert.Equal(AgentTurnErrorCodes.ProviderUnavailable, netSink.LastFailure?.Code);

        // Unknown error
        var unknownSink = new RecordingTurnSink();
        var unknownPipeline = CreatePipeline(new ThrowingChatClient(new InvalidOperationException("Unexpected boom")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => unknownPipeline.ExecuteTurnAsync(
            new BrainId("local"),
            static () => new AllowAllDecisionGate(),
            static () => throw new InvalidOperationException("Not called"),
            CreateRequest(),
            [],
            unknownSink,
            ct: ct));
        Assert.Equal(AgentTurnErrorCodes.UnknownError, unknownSink.LastFailure?.Code);
        Assert.Equal("Unexpected boom", unknownSink.LastFailure?.TechnicalDetail);
    }

    private static TurnPipeline CreatePipeline(IChatClient? client = null, Exception? factoryThrows = null) =>
        new(
            new StubClientFactory(client, factoryThrows),
            new CompositeEmbeddingGenerator(),
            Microsoft.Extensions.Options.Options.Create(new AssistantOptions { EnableSystemOneFastPath = false }),
            TimeProvider.System);

    private static AgentTurnRequested CreateRequest() => new(
        ConversationId: "c-err",
        UserEntryId: "u-1",
        AgentHandle: "ino",
        Prompt: "Test prompt",
        Authority: AgentTurnAuthority.SharedRoomOnly("room"),
        ReplySink: null);

    private sealed class StubClientFactory(IChatClient? client, Exception? factoryThrows) : IProviderChatClientFactory
    {
        public Task<(IChatClient Client, string ModelId)> CreateAsync(
            BrainId brain,
            ModelRole role,
            ModelId? explicitModel,
            ProviderRouterSnapshotDto? routerSnapshot,
            CancellationToken ct = default)
        {
            if (factoryThrows is not null)
            {
                throw factoryThrows;
            }

            return Task.FromResult((client!, "test/model"));
        }
    }

    private sealed class ThrowingChatClient : IChatClient
    {
        private readonly Exception _ex;

        public ThrowingChatClient(Exception ex, int? httpStatus = null)
            => _ex = httpStatus is { } code && ex is ClientResultException
                ? new HttpStatusClientResultException(ex.Message, code)
                : ex;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => throw _ex;

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            throw _ex;
#pragma warning disable CS0162
            yield break;
#pragma warning restore CS0162
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private sealed class HttpStatusClientResultException(string message, int status)
        : ClientResultException(message, new StubPipelineResponse(status));

    private sealed class StubPipelineResponse(int status) : System.ClientModel.Primitives.PipelineResponse
    {
        public override int Status => status;
        public override string ReasonPhrase => ((HttpStatusCode)status).ToString();
        protected override System.ClientModel.Primitives.PipelineResponseHeaders HeadersCore => throw new NotImplementedException();
        public override Stream? ContentStream { get; set; }
        public override BinaryData Content => BinaryData.FromString(string.Empty);
        public override BinaryData BufferContent(CancellationToken cancellationToken = default) => Content;
        public override ValueTask<BinaryData> BufferContentAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(Content);
        public override void Dispose() { }
    }

    private sealed class AllowAllDecisionGate : Neuron, IDecisionGate
    {
        public Task<GiTurnReceipt> EvaluateTurnAsync(string conversationId, string agentHandle, string prompt, CancellationToken ct = default)
            => Task.FromResult(new GiTurnReceipt($"{conversationId}:0", Allowed: true, Reason: "ok"));
    }

    private sealed class RecordingTurnSink : Neuron, IAgentTurnSink
    {
        public AgentTurnFailure? LastFailure { get; private set; }
        public string? LastLegacyError { get; private set; }

        public Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default)
            => Task.FromResult("r-test-1");

        public Task StreamEventAsync(AgentTurnStreamEvent evt, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards = null, string? modelId = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task FailReplyAsync(string replyId, string error, CancellationToken ct = default)
        {
            LastLegacyError = error;
            return Task.CompletedTask;
        }

        public Task FailReplyAsync(string replyId, AgentTurnFailure failure, CancellationToken ct = default)
        {
            LastFailure = failure;
            return Task.CompletedTask;
        }
    }
}
