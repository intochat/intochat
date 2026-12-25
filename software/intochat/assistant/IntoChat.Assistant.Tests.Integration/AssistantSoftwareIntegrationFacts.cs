using DigitalBrain;
using IntoChat.Contracts;
using IntoChat.Assistant;
using IntoChat.Invocation;
using IntoChat.Modules.AI.Agents;
using IntoChat.Software;
using IntoChat.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Assistant.Tests.Integration;

public sealed class InoSoftwareIntegrationFacts
{
    [Fact]
    public async Task InoSoftwareBootsInOrleansTestClusterAndExecutesTurnPipeline()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<AssistantSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.OrleansTestCluster, harness.Mode);
        Assert.Equal(new BrainId("owner"), harness.Brain.Id);

        var services = new ServiceCollection();
        services.AddSoftware<AssistantSoftware, AssistantOptions, AssistantOptionsValidator>(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var pipeline = provider.GetRequiredService<AssistantTurnPipeline>();
        var turn = await pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest(
                BrainId: harness.Brain.Id.Value,
                Prompt: "Summarize workspace status"),
            ct);

        Assert.Equal("Completed", turn.Receipt.OutcomeStatus);
        Assert.False(string.IsNullOrWhiteSpace(turn.ReplyText));
        Assert.Equal("assistant-local-fallback", turn.ModelId);
    }

    [Fact]
    public async Task AssistantStreamsTokensViaOrleansIAsyncEnumerableAndCallsMcpTool()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<AssistantSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: ct);

        // Verify Orleans IAsyncEnumerable<AssistantTurnEvent> streaming on IAgentAsk
        var askGrain = harness.Brain.Get<IAgentAsk>(new NeuronId(harness.Brain.Id, "ai.ask", "default"));
        var events = new List<AssistantTurnEvent>();
        await foreach (var ev in askGrain.StreamAsk(new AgentAskRequest(Prompt: "Stream status"), ct))
        {
            events.Add(ev);
        }

        Assert.Contains(events, static e => e.Kind == "delta" && !string.IsNullOrWhiteSpace(e.Text));
        Assert.Contains(events, static e => e.Kind == "completed");

        // Verify ISoftwareMcpToolProvider tools are auto-mounted into AssistantTurnPipeline
        var mcp = new RecordingMcpToolProvider();
        var pipeline = new AssistantTurnPipeline(
            new CognitiveTurnPreflight(),
            new CapabilityGapAdvisor(),
            Options.Create(new AssistantOptions { EnableSystemOneFastPath = false }),
            mcpTools: mcp);

        var streamedChunks = new List<AssistantTurnEvent>();
        await foreach (var ev in pipeline.StreamTurnAsync(
            new ResonanceTurnRequest(
                BrainId: harness.Brain.Id.Value,
                Prompt: "Set formula in GridCraft",
                ChatClient: new StreamingMcpStubChatClient()),
            ct))
        {
            streamedChunks.Add(ev);
        }

        Assert.Single(mcp.Calls);
        Assert.Equal(new SoftwareId("artcraft", "gridcraft"), mcp.Calls[0].SoftwareId);
        Assert.Equal("set_formula", mcp.Calls[0].ToolName);
        Assert.True(streamedChunks.Count(static e => e.Kind == "delta") >= 2);
        Assert.Equal("completed", streamedChunks[^1].Kind);
    }

    [Fact]
    public async Task InoStatelessWorkerInvokesSoftwareContractToolAndEmitsTurnCompletedSignal()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<AssistantSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: ct);

        // Verify [StatelessWorker] IAgentAsk grain is activatable on OrleansTestCluster
        var askGrain = harness.Brain.Get<IAgentAsk>(new NeuronId(harness.Brain.Id, "ai.ask", "default"));
        var grainResult = await askGrain.AskAgent(new AgentAskRequest(Prompt: "Ping worker"), ct);
        Assert.False(string.IsNullOrWhiteSpace(grainResult.Answer));

        // Verify end-to-end contract tool invocation + AssistantTurnCompleted emission
        var dispatcher = new RecordingContractDispatcher();
        var signalSink = new RecordingSignalSink();
        var pipeline = new AssistantTurnPipeline(
            new CognitiveTurnPreflight(),
            new CapabilityGapAdvisor(),
            Options.Create(new AssistantOptions { EnableSystemOneFastPath = false }),
            contractDispatcher: dispatcher,
            signalSink: signalSink);

        var toolCallingClient = new ToolCallingStubChatClient();
        var turn = await pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest(
                BrainId: harness.Brain.Id.Value,
                Prompt: "Create a task to ship Wave 3",
                ChatClient: toolCallingClient),
            ct);

        Assert.Single(dispatcher.Invocations);
        Assert.Equal("tasks", dispatcher.Invocations[0].Contract);
        Assert.Equal("CreateTask", dispatcher.Invocations[0].Method);
        Assert.Contains("tasks.CreateTask", turn.Receipt.ActiveSkillIds);
        Assert.Contains("task-42", turn.ReplyText);

        var completedSignal = Assert.Single(signalSink.Signals.OfType<AssistantTurnCompleted>());
        Assert.Equal(harness.Brain.Id.Value, completedSignal.BrainId);
        Assert.Contains("tasks.CreateTask", completedSignal.ToolsCalled);
    }

    private sealed class RecordingContractDispatcher : ISoftwareContractDispatcher
    {
        public List<ContractInvocationRequest> Invocations { get; } = [];

        public IReadOnlyList<ContractDescriptor> ListContracts()
            => [new ContractDescriptor("tasks", "IntoChat.Tasks.ITasks", "ITasks", "IntoChat.Tasks", "tasks", false, new HashSet<string> { "tasks" }, [new ContractMethod("CreateTask", "Task<string> CreateTask(string title)", false)])];

        public Task<ContractInvocationResult> InvokeAsync(ContractInvocationRequest request, CancellationToken cancellationToken = default)
        {
            Invocations.Add(request);
            return Task.FromResult(new ContractInvocationResult(true, "{\"id\":\"task-42\",\"status\":\"created\"}"));
        }
    }

    private sealed class RecordingSignalSink : IGrainSignalSink
    {
        public List<Signal> Signals { get; } = [];

        public Task PublishAsync(NeuronId source, Signal signal, bool ephemeral = false, CancellationToken ct = default)
        {
            Signals.Add(signal);
            return Task.CompletedTask;
        }
    }

    private sealed class ToolCallingStubChatClient : IChatClient
    {
        private int _calls;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            _calls++;
            if (_calls == 1)
            {
                var call = new FunctionCallContent(
                    "call-1",
                    "software_call",
                    new Dictionary<string, object?>
                    {
                        ["contract"] = "tasks",
                        ["method"] = "CreateTask",
                        ["key"] = "default",
                        ["argumentsJson"] = "{\"title\":\"Ship Wave 3\"}",
                    });
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, [call])) { ModelId = "stub-tool-caller" });
            }

            var toolResult = messages
                .SelectMany(static m => m.Contents.OfType<FunctionResultContent>())
                .Select(static r => r.Result?.ToString())
                .FirstOrDefault() ?? string.Empty;

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, $"Created via contract: {toolResult}")) { ModelId = "stub-tool-caller" });
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<ChatResponseUpdate>();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class RecordingMcpToolProvider : ISoftwareMcpToolProvider
    {
        public List<(SoftwareId SoftwareId, string ToolName, string ArgumentsJson)> Calls { get; } = [];

        public IReadOnlyList<SoftwareDescriptor> ListMcpSoftware()
            => [new SoftwareDescriptor(new SoftwareId("artcraft", "gridcraft"), "1.0.0")
            {
                Title = "GridCraft",
                Mcp = SoftwareMcp.Stdio("gridcraft", ["--mcp"]),
            }];

        public Task<IReadOnlyList<SoftwareMcpToolInfo>> ListToolsAsync(
            SoftwareId softwareId,
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SoftwareMcpToolInfo>>([new("set_formula", "Set cell formula", "{}")]);

        public Task<SoftwareMcpCallResult> InvokeToolAsync(
            SoftwareId softwareId,
            string toolName,
            string argumentsJson = "{}",
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
        {
            Calls.Add((softwareId, toolName, argumentsJson));
            return Task.FromResult(new SoftwareMcpCallResult(true, "{\"value\":42}"));
        }
    }

    private sealed class StreamingMcpStubChatClient : IChatClient
    {
        private int _calls;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "done")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            _calls++;
            if (_calls == 1)
            {
                var call = new FunctionCallContent(
                    "mcp-1",
                    "software_call_mcp",
                    new Dictionary<string, object?>
                    {
                        ["owner"] = "artcraft",
                        ["name"] = "gridcraft",
                        ["toolName"] = "set_formula",
                        ["argumentsJson"] = "{\"cell\":\"B51\",\"formula\":\"=SUM(B2:B50)\"}",
                    });
                yield return new ChatResponseUpdate(ChatRole.Assistant, [call]) { ModelId = "stub-streaming" };
                yield break;
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant, "Updated ") { ModelId = "stub-streaming" };
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "B51 = 42.") { ModelId = "stub-streaming" };
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
