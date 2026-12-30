using System.Text.Json;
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

    [Fact]
    public async Task SelectToolsForQueryAsyncSkipsCatalogAndEmbeddingOnWhitespaceQuery()
    {
        var ct = TestContext.Current.CancellationToken;
        var embedder = new CountingEmbeddingGenerator();
        var contributor = new CountingToolContributor(
            new SoftwareToolDescriptor("custom_report", "Generate a custom financial report."));
        var mcp = new StubMcpToolProvider(
            [new SoftwareDescriptor(new SoftwareId("test", "mcp-a"), "1.0.0")],
            (_, _) => Task.FromResult<IReadOnlyList<SoftwareMcpToolInfo>>(
                [new SoftwareMcpToolInfo("mcp_lookup", "Lookup MCP records.", """{"type":"object","properties":{}}""")]));

        var provider = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(embedder),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [contributor],
            mcpToolProvider: mcp);

        Assert.Empty(await provider.SelectToolsForQueryAsync(null, ct));
        Assert.Empty(await provider.SelectToolsForQueryAsync(string.Empty, ct));
        Assert.Empty(await provider.SelectToolsForQueryAsync("   \t\r\n  ", ct));

        Assert.Equal(0, contributor.DescribeCalls);
        Assert.Equal(0, mcp.ListToolsCalls);
        Assert.Equal(0, embedder.GenerateCalls);
    }

    [Fact]
    public async Task SelectToolsForQueryAsyncSkipsEmbeddingOnPureGreetingWithHydratedEmbedder()
    {
        var ct = TestContext.Current.CancellationToken;
        var embedder = new CountingEmbeddingGenerator();
        var provider = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(embedder),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [],
            neuronProxies: new StubNeuronProxies());

        var selected = await provider.SelectToolsForQueryAsync("Hey, who are you?", ct);
        Assert.Empty(selected);
        Assert.Equal(0, embedder.GenerateCalls);
    }

    [Fact]
    public async Task SelectToolsForQueryAsyncDiscoversMcpToolsConcurrentlyWithPartialFailureIsolationAndDeterministicOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        var alphaId = new SoftwareId("test", "alpha");
        var brokenId = new SoftwareId("test", "broken");
        var gammaId = new SoftwareId("test", "gamma");

        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;

        var mcp = new StubMcpToolProvider(
            [
                new SoftwareDescriptor(alphaId, "1.0.0"),
                new SoftwareDescriptor(brokenId, "1.0.0"),
                new SoftwareDescriptor(gammaId, "1.0.0"),
            ],
            async (softwareId, token) =>
            {
                if (softwareId == brokenId)
                {
                    throw new InvalidOperationException("simulated mcp failure");
                }

                if (Interlocked.Increment(ref entered) >= 2)
                {
                    bothEntered.TrySetResult();
                }

                await bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);

                if (softwareId == alphaId)
                {
                    return
                    [
                        new SoftwareMcpToolInfo("shared_action", "Alpha shared action", """{"type":"object","properties":{"alpha":{"type":"string"}}}"""),
                        new SoftwareMcpToolInfo("alpha_only_tool", "Run alpha diagnostics", """{"type":"object","properties":{}}"""),
                    ];
                }

                return
                [
                    new SoftwareMcpToolInfo("shared_action", "Gamma shared action", """{"type":"object","properties":{"gamma":{"type":"string"}}}"""),
                    new SoftwareMcpToolInfo("gamma_only_tool", "Run gamma diagnostics", """{"type":"object","properties":{}}"""),
                ];
            });

        var provider = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [],
            mcpToolProvider: mcp);

        var selected = await provider.SelectToolsForQueryAsync("shared_action alpha_only_tool gamma_only_tool", ct);
        Assert.Equal(3, mcp.ListToolsCalls);

        var shared = Assert.Single(selected, static t => t.Name == "shared_action");
        Assert.Equal("Alpha shared action", shared.Description);
        Assert.Contains(selected, static t => t.Name == "alpha_only_tool");
        Assert.Contains(selected, static t => t.Name == "gamma_only_tool");

        using var cts = new CancellationTokenSource();
        var cancelingMcp = new StubMcpToolProvider(
            [new SoftwareDescriptor(alphaId, "1.0.0")],
            async (_, token) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(10), token);
                return [];
            });
        var cancelingProvider = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: [],
            mcpToolProvider: cancelingMcp);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => cancelingProvider.SelectToolsForQueryAsync("alpha diagnostics", cts.Token));
    }

    [Fact]
    public async Task ContributedAndMcpToolSchemasAreCachedAndFallbackOnInvalidJson()
    {
        var ct = TestContext.Current.CancellationToken;
        const string validSchema = """{"type":"object","properties":{"query":{"type":"string"}},"required":["query"]}""";
        var contributor = new CountingToolContributor(
            new SoftwareToolDescriptor("contrib_valid_schema", "Query valid contributed schema", ParametersSchemaJson: validSchema),
            new SoftwareToolDescriptor("contrib_invalid_schema", "Query invalid contributed schema", ParametersSchemaJson: "{invalid-json"),
            new SoftwareToolDescriptor("contrib_empty_schema", "Query empty contributed schema", ParametersSchemaJson: null));

        var mcp = new StubMcpToolProvider(
            [new SoftwareDescriptor(new SoftwareId("test", "schemas"), "1.0.0")],
            (_, _) => Task.FromResult<IReadOnlyList<SoftwareMcpToolInfo>>(
                [
                    new SoftwareMcpToolInfo("mcp_valid_schema", "Query valid mcp schema", validSchema),
                    new SoftwareMcpToolInfo("mcp_invalid_schema", "Query invalid mcp schema", "not-json"),
                ]));

        for (var turn = 0; turn < 2; turn++)
        {
            var provider = new CapabilityRoutingContextProvider(
                new CompositeEmbeddingGenerator(),
                new BrainId("owner"),
                AgentTurnAuthority.OwnerTrusted(),
                signalSink: null,
                contributors: [contributor],
                mcpToolProvider: mcp);

            var selected = await provider.SelectToolsForQueryAsync(
                "contrib_valid_schema contrib_invalid_schema contrib_empty_schema mcp_valid_schema mcp_invalid_schema",
                ct);

            var contribValid = Assert.IsAssignableFrom<AIFunction>(Assert.Single(selected, static t => t.Name == "contrib_valid_schema"));
            Assert.True(contribValid.JsonSchema.GetProperty("properties").TryGetProperty("query", out _));

            var mcpValid = Assert.IsAssignableFrom<AIFunction>(Assert.Single(selected, static t => t.Name == "mcp_valid_schema"));
            Assert.True(mcpValid.JsonSchema.GetProperty("properties").TryGetProperty("query", out _));

            foreach (var fallbackName in new[] { "contrib_invalid_schema", "contrib_empty_schema", "mcp_invalid_schema" })
            {
                var fn = Assert.IsAssignableFrom<AIFunction>(Assert.Single(selected, t => t.Name == fallbackName));
                Assert.Equal(JsonValueKind.Object, fn.JsonSchema.ValueKind);
                Assert.Equal("object", fn.JsonSchema.GetProperty("type").GetString());
            }
        }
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

    private sealed class CountingEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        private int _generateCalls;
        public int GenerateCalls => Volatile.Read(ref _generateCalls);

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _generateCalls);
            var embeddings = new GeneratedEmbeddings<Embedding<float>>();
            foreach (var _ in values)
            {
                var vec = new float[CompositeEmbeddingGenerator.Dimensions];
                vec[0] = 1f;
                embeddings.Add(new Embedding<float>(vec));
            }

            return Task.FromResult(embeddings);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class CountingToolContributor(params SoftwareToolDescriptor[] descriptors) : ISoftwareToolContributor
    {
        private int _describeCalls;
        public int DescribeCalls => Volatile.Read(ref _describeCalls);

        public IReadOnlyList<SoftwareToolDescriptor> DescribeTools()
        {
            Interlocked.Increment(ref _describeCalls);
            return descriptors;
        }

        public Task<string> InvokeAsync(BrainId brain, string toolName, JsonElement arguments, CancellationToken ct = default)
            => Task.FromResult("ok");
    }

    private sealed class StubMcpToolProvider(
        IReadOnlyList<SoftwareDescriptor> software,
        Func<SoftwareId, CancellationToken, Task<IReadOnlyList<SoftwareMcpToolInfo>>> listTools) : ISoftwareMcpToolProvider
    {
        private int _listToolsCalls;
        public int ListToolsCalls => Volatile.Read(ref _listToolsCalls);

        public IReadOnlyList<SoftwareDescriptor> ListMcpSoftware() => software;

        public Task<IReadOnlyList<SoftwareMcpToolInfo>> ListToolsAsync(
            SoftwareId softwareId,
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
        {
            Interlocked.Increment(ref _listToolsCalls);
            return listTools(softwareId, ct);
        }

        public Task<SoftwareMcpCallResult> InvokeToolAsync(
            SoftwareId softwareId,
            string toolName,
            string argumentsJson = "{}",
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
            => Task.FromResult(new SoftwareMcpCallResult(true, "ok"));
    }
}
