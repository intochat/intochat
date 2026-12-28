using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[JsonSerializable(typeof(SampleClassification))]
internal sealed partial class GuardrailTestJsonContext : JsonSerializerContext;

internal sealed record SampleClassification(string Category, int Priority);

[Binding]
public sealed class LocalRuntimeGuardrailsSteps
{
    private CapturingChatClient? _capturingClient;
    private IChatClient? _contextFloorClient;
    private IChatClient? _sanitizerClient;
    private IChatClient? _guardedClient;
    private string _visibleText = string.Empty;
    private string _reasoningText = string.Empty;
    private readonly ConcurrentDictionary<string, long> _observedInstruments = new(StringComparer.Ordinal);

    [Given("a local Ollama chat client wrapped in OllamaContextFloorChatClient")]
    public void GivenOllamaClientWrappedInContextFloor()
    {
        _capturingClient = new CapturingChatClient();
        _contextFloorClient = new OllamaContextFloorChatClient(_capturingClient);
    }

    [When("a turn with 30 MCP tools is dispatched")]
    public async Task WhenTurnWith30ToolsDispatched()
    {
        var tools = Enumerable.Range(0, 30)
            .Select(i => (AITool)AIFunctionFactory.Create(
                (string arg) => arg,
                name: $"mcp_tool_{i}",
                description: $"Synthetic MCP tool #{i} for context floor verification"))
            .ToList();

        var options = new ChatOptions { Tools = tools };
        _ = await _contextFloorClient!.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Run the appropriate tool.")],
            options);
    }

    [Then(@"the outbound ChatOptions\.AdditionalProperties\[""num_ctx""\] is at least 16384")]
    public void ThenNumCtxIsAtLeast16384()
    {
        Assert.NotNull(_capturingClient?.LastOptions);
        Assert.NotNull(_capturingClient!.LastOptions!.AdditionalProperties);
        Assert.True(_capturingClient.LastOptions.AdditionalProperties!.TryGetValue("num_ctx", out var raw));
        var numCtx = Assert.IsType<int>(raw);
        Assert.True(numCtx >= 16_384, $"Expected num_ctx >= 16384, got {numCtx}.");
    }

    [Given(@"a streaming response emitting chunks ""(.*)"", ""(.*)"", ""(.*)""")]
    public void GivenStreamingResponseEmittingThreeChunks(string c1, string c2, string c3)
    {
        var inner = new ScriptedChatClient(
            new ChatResponseUpdate(ChatRole.Assistant, c1),
            new ChatResponseUpdate(ChatRole.Assistant, c2),
            new ChatResponseUpdate(ChatRole.Assistant, c3));
        _sanitizerClient = new ReasoningStreamSanitizerChatClient(inner);
    }

    [Given(@"a streaming response emitting ""(.*)""")]
    public void GivenStreamingResponseEmittingOneChunk(string chunk)
    {
        var inner = new ScriptedChatClient(new ChatResponseUpdate(ChatRole.Assistant, chunk));
        _sanitizerClient = new ReasoningStreamSanitizerChatClient(inner);
    }

    [When("processed by ReasoningStreamSanitizerChatClient")]
    public async Task WhenProcessedBySanitizer()
    {
        var visible = new StringBuilder();
        var reasoning = new StringBuilder();

        await foreach (var update in _sanitizerClient!.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
        {
            foreach (var content in update.Contents)
            {
                if (content is TextContent tc)
                {
                    visible.Append(tc.Text);
                }
                else if (content is TextReasoningContent rc)
                {
                    reasoning.Append(rc.Text);
                }
            }
        }

        _visibleText = visible.ToString();
        _reasoningText = reasoning.ToString();
    }

    [Then(@"visible TextContent concatenates to exactly ""(.*)""")]
    public void ThenVisibleTextConcatenatesTo(string expected)
    {
        Assert.Equal(expected, _visibleText);
    }

    [Then(@"TextReasoningContent concatenates to ""(.*)""")]
    public void ThenReasoningTextConcatenatesTo(string expected)
    {
        Assert.Equal(expected, _reasoningText);
    }

    [Then(@"visible TextContent is empty and TextReasoningContent contains ""(.*)""")]
    public void ThenVisibleEmptyAndReasoningContains(string expected)
    {
        Assert.Equal(string.Empty, _visibleText);
        Assert.Contains(expected, _reasoningText, StringComparison.Ordinal);
    }

    [Given("a guarded chat client built with BuildGuardedChatClient over a flaky provider")]
    public void GivenGuardedChatClientOverFlakyProvider()
    {
        var flaky = new FlakyOnceChatClient(
            new ChatResponseUpdate(ChatRole.Assistant, "<think>transient retry thought</think>Recovered reply"));
        var pipeline = SmartRoutingChatClientFactory.CreateDefaultResiliencePipeline(TimeProvider.System);
        _guardedClient = SmartRoutingChatClientFactory.BuildGuardedChatClient(
            flaky,
            pipeline,
            applyOllamaContextFloor: true);
    }

    [When("a streaming turn succeeds after one transient HttpRequestException")]
    public async Task WhenStreamingTurnSucceedsAfterTransientFailure()
    {
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == IntoChatTelemetry.ServiceName
                || instrument.Name.StartsWith("gen_ai.", StringComparison.Ordinal))
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
            _observedInstruments.AddOrUpdate(instrument.Name, measurement, (_, prev) => prev + measurement));
        listener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
            _observedInstruments.AddOrUpdate(instrument.Name, 1, (_, prev) => prev + 1));
        listener.Start();

        var visible = new StringBuilder();
        var reasoning = new StringBuilder();
        await foreach (var update in _guardedClient!.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "retry test")]))
        {
            foreach (var content in update.Contents)
            {
                if (content is TextContent tc)
                {
                    visible.Append(tc.Text);
                }
                else if (content is TextReasoningContent rc)
                {
                    reasoning.Append(rc.Text);
                }
            }
        }

        _visibleText = visible.ToString();
        _reasoningText = reasoning.ToString();
    }

    [Then(@"the visible reply is ""(.*)"" with zero leaked reasoning tags")]
    public void ThenVisibleReplyHasZeroLeakedTags(string expected)
    {
        Assert.Equal(expected, _visibleText);
        Assert.DoesNotContain("<think>", _visibleText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("transient retry thought", _reasoningText, StringComparison.Ordinal);
    }

    [Then("telemetry counters for context floor, reasoning tags stripped, and gen_ai duration are recorded")]
    public void ThenTelemetryCountersAreRecorded()
    {
        Assert.True(_observedInstruments.TryGetValue("intochat.ai.context_floor_applied", out var floorCount) && floorCount > 0);
        Assert.True(_observedInstruments.TryGetValue("intochat.ai.reasoning_tags_stripped", out var strippedCount) && strippedCount > 0);
        Assert.True(_observedInstruments.TryGetValue("gen_ai.client.operation.duration", out var genAiCount) && genAiCount > 0);
    }

    [Then("llama-server launch arguments include flash attention, q8_0 KV cache, and context >= 16384")]
    public void ThenLlamaServerLaunchArgumentsIncludeGuardrails()
    {
        var hw = new Hardware(32L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024, [Accelerator.Cuda]);
        var args = LocalLlamaCppRuntime.BuildLaunchArguments(
            @"C:\models\LFM3-1.7B-Uncensored-AD-Q4_K_M.gguf",
            "lfm3-1.7b-uncensored",
            18080,
            hw,
            contextWindowTokens: 16_384);

        var ctxIndex = Array.IndexOf(args, "-c");
        Assert.True(ctxIndex >= 0 && ctxIndex + 1 < args.Length);
        Assert.True(int.Parse(args[ctxIndex + 1]) >= 16_384);
        Assert.Contains("-fa", args);
        Assert.Contains("-ctk", args);
        Assert.Contains("-ctv", args);
        Assert.Contains("q8_0", args);
        Assert.Contains("--jinja", args);
    }

    [Then("StructuredJsonClassifier deserializes via TryGetTypeInfo and LocalSelfHosted splits Fast, Chat, and Think")]
    public void ThenStructuredJsonAndLocalDefaultsVerified()
    {
        var opts = new JsonSerializerOptions { TypeInfoResolver = GuardrailTestJsonContext.Default };
        Assert.True(StructuredJsonClassifier.TryDeserialize<SampleClassification>("""{"Category":"billing","Priority":1}""", opts, out var parsed));
        Assert.NotNull(parsed);
        Assert.Equal("billing", parsed!.Category);
        Assert.Equal(1, parsed.Priority);

        var emptyOpts = new JsonSerializerOptions();
        Assert.False(StructuredJsonClassifier.TryDeserialize<SampleClassification>("""{"Category":"billing","Priority":1}""", emptyOpts, out _));

        var local = ModelPreset.LocalSelfHosted.Roles;
        Assert.NotEqual(local[IntoChat.Sdk.AI.Models.ModelRole.Fast], local[IntoChat.Sdk.AI.Models.ModelRole.Chat]);
        Assert.NotEqual(local[IntoChat.Sdk.AI.Models.ModelRole.Fast], local[IntoChat.Sdk.AI.Models.ModelRole.Think]);
        Assert.Equal(KnownModels.Lfm317BUncensored.Id, local[IntoChat.Sdk.AI.Models.ModelRole.Fast]);
        Assert.Equal(KnownModels.Qwen3Abliterated14B.Id, local[IntoChat.Sdk.AI.Models.ModelRole.Think]);
    }

    private sealed class CapturingChatClient : IChatClient
    {
        public ChatOptions? LastOptions { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastOptions = options;
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "ok");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FlakyOnceChatClient(params ChatResponseUpdate[] updates) : IChatClient
    {
        private int _attempts;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _attempts) == 1)
            {
                throw new HttpRequestException("Simulated transient provider error");
            }

            foreach (var u in updates)
            {
                await Task.Yield();
                yield return u;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
