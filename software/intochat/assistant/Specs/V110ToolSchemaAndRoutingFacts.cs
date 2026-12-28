using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Tools;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Context;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Software.Assistant.Internal.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using Xunit;

namespace IntoChat.Software.Assistant.Specs;

public sealed class V110ToolSchemaAndRoutingFacts
{
    [Fact]
    public void AllDigitalBrainToolFunctionsBuildSchemasUnderAotJsonContext()
    {
        var proxies = new StubNeuronProxies();
        var dispatcher = new StubContractDispatcher();
        var brain = new BrainId("owner");

        AITool[] tools =
        [
            DigitalBrainToolFunctions.CreateNeuronsSearch(dispatcher),
            DigitalBrainToolFunctions.CreateNeuronCall(dispatcher, brain),
            DigitalBrainToolFunctions.CreateOrchestrationActive(proxies, brain),
            DigitalBrainToolFunctions.CreateOrchestrationSteer(proxies, brain),
            DigitalBrainToolFunctions.CreateOrchestrationSpawn(proxies, brain, "main"),
            DigitalBrainToolFunctions.CreateModelTransfersList(proxies, brain),
            DigitalBrainToolFunctions.CreateModelTransferControl(proxies, brain),
            DigitalBrainToolFunctions.CreateNotificationsList(proxies, brain),
            DigitalBrainToolFunctions.CreateModelsActive(proxies, brain),
            DigitalBrainToolFunctions.CreateSettingsUpdate(proxies, brain),
            DigitalBrainToolFunctions.CreateAgentList(proxies, brain),
            DigitalBrainToolFunctions.CreateAgentCreate(proxies, brain),
            DigitalBrainToolFunctions.CreateAgentDelegate(proxies, brain, "main"),
        ];

        foreach (var tool in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Name));
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
            Assert.DoesNotContain("DigitalBrain", tool.Description, StringComparison.OrdinalIgnoreCase);

            var fn = Assert.IsAssignableFrom<AIFunction>(tool);
            Assert.Equal(System.Text.Json.JsonValueKind.Object, fn.JsonSchema.ValueKind);
        }
    }

    [Fact]
    public async Task CapabilityRoutingContextProviderReturnsZeroToolsOnGreetingWithLiveProxies()
    {
        var provider = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [],
            neuronProxies: new StubNeuronProxies());

        var selected = await provider.SelectToolsForQueryAsync("Hey, who are you?", TestContext.Current.CancellationToken);
        Assert.Empty(selected);

        var darkModeTools = await provider.SelectToolsForQueryAsync("Switch to dark mode", TestContext.Current.CancellationToken);
        Assert.Contains(darkModeTools, static t => t.Name == "settings_update");

        var openTools = await provider.SelectToolsForQueryAsync("Open Book1.xlsx in GridCraft", TestContext.Current.CancellationToken);
        Assert.Contains(openTools, static t => t.Name == "window_open");
    }

    [Fact(Explicit = true)]
    public async Task LiveOllamaTurnAnswersGreetingAsInoWithZeroToolsAndZeroLeaks()
    {
        var ct = TestContext.Current.CancellationToken;
        var model = "huihui_ai/qwen3-abliterated:14b";
        var factory = new LiveOllamaFactory(new Uri("http://127.0.0.1:11434"), model);
        var pipeline = new TurnPipeline(
            factory,
            new CompositeEmbeddingGenerator(),
            Options.Create(new AssistantOptions { EnableSystemOneFastPath = false }),
            TimeProvider.System,
            neuronProxies: new StubNeuronProxies());

        var req = new AgentTurnRequested(
            ConversationId: "live-verify",
            UserEntryId: Guid.NewGuid().ToString("N"),
            AgentHandle: "assistant",
            Prompt: "Hey, who are you?",
            Authority: AgentTurnAuthority.OwnerTrusted(),
            ReplySink: null,
            Role: ModelRole.Medium);

        var res = await pipeline.ExecuteTurnAsync(
            new BrainId("owner"),
            () => throw new ArgumentException("no gate"),
            () => throw new ArgumentException("no memory"),
            req,
            [],
            sink: null,
            getModels: null,
            ct: ct);

        Assert.Null(res.Error);
        Assert.False(string.IsNullOrWhiteSpace(res.Text));
        Assert.Contains("Ino", res.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("</think>", res.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<think>", res.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DigitalBrain", res.Text, StringComparison.OrdinalIgnoreCase);
        TestContext.Current.TestOutputHelper?.WriteLine($"LIVE_OLLAMA_REPLY: {res.Text}");
    }

    private sealed class LiveOllamaFactory(Uri uri, string model) : IProviderChatClientFactory
    {
        public Task<(IChatClient Client, string ModelId)> CreateAsync(BrainId brain, ModelRole role, ModelId? explicitModel, CancellationToken ct = default)
            => CreateAsync(brain, role, explicitModel, null, ct);

        public Task<(IChatClient Client, string ModelId)> CreateAsync(BrainId brain, ModelRole role, ModelId? explicitModel, ProviderRouterSnapshotDto? routerSnapshot, CancellationToken ct = default)
        {
            IChatClient raw = new OllamaApiClient(uri, model);
            IChatClient sanitized = new ReasoningStreamSanitizerChatClient(raw);
            return Task.FromResult((sanitized, $"ollama/{model}"));
        }
    }

    private sealed class StubNeuronProxies : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => throw new ArgumentException("not hosted");
    }

    private sealed class StubContractDispatcher : ISoftwareContractDispatcher
    {
        public IReadOnlyList<ContractDescriptor> ListContracts() => [];
        public Task<ContractInvocationResult> InvokeAsync(ContractInvocationRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new ContractInvocationResult(true, "{}"));
    }
}
