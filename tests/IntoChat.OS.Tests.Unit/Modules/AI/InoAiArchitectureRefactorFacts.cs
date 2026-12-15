using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI;

public sealed class InoAiArchitectureRefactorFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void MultilingualPromptPinsTier0CoreToolsInsteadOfAlphabeticalSlice()
    {
        var pool = new List<AIFunction>();
        for (var i = 0; i < 20; i++)
        {
            var fillerName = $"alpha_filler_{i:00}";
            pool.Add(AIFunctionFactory.Create(() => "noop", fillerName, "Filler OS tool"));
        }

        pool.Add(AIFunctionFactory.Create(() => "mem", "ai_brain_memory_search_memory", "Search memory"));
        pool.Add(AIFunctionFactory.Create(() => "files", "files_read", "Read workspace file"));
        pool.Add(AIFunctionFactory.Create(() => "tasks", "tasks_list", "List tasks"));
        pool.Add(AIFunctionFactory.Create(() => "web", "web_search", "Search the web"));

        var selected = AgentToolSet.SelectInitial(
            pool,
            "DYD_D�D�D D, D�D_D, D�D�D'D���D, D, D�D�D1D'D, D���D�?D��^D�D,D� D�D�D�D�,D�D, D� D�D�D��?�,D,",
            fastPath: null,
            hasMetaDiscovery: true);

        var names = selected.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("ai_brain_memory_search_memory", names);
        Assert.Contains("files_read", names);
        Assert.Contains("tasks_list", names);
        Assert.Contains("web_search", names);
        Assert.DoesNotContain("alpha_filler_00", names);
    }

    [Fact]
    public async Task BeginTurnSliceAndAppendCompactionCheckpointKeepPostSummaryWindowIsolated()
    {
        var brain = new BrainId("compaction-owner");
        var services = new ServiceCollection()
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = services;
        });
        os.Register<ConversationNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var conv = os.Brain.Get<IConversation>("conversations/long-thread");

        var msg1 = await conv.PostUserMessage("Turn 1 question", clientMessageId: "c-1", ct: Ct);
        await conv.PostReply("ino", "Turn 1 answer", ct: Ct);
        var msg2 = await conv.PostUserMessage("Turn 2 question", clientMessageId: "c-2", ct: Ct);
        var reply2 = await conv.PostReply("ino", "Turn 2 answer", ct: Ct);

        await conv.AppendCompactionCheckpoint("ino", reply2.Id, "Summary of turns 1 and 2.", Ct);

        var msg3 = await conv.PostUserMessage("Turn 3 after checkpoint", clientMessageId: "c-3", ct: Ct);
        var slice = await conv.BeginTurnSlice("ino", msg3.Id.Value, Ct);

        Assert.False(slice.AlreadyAnswered);
        Assert.Equal("Summary of turns 1 and 2.", slice.LatestSummary);
        Assert.Equal(reply2.Id, slice.SummaryUpTo);
        Assert.Empty(slice.PostSummaryEntries);
        Assert.Equal("Turn 3 after checkpoint", slice.CurrentSaid?.Text);
        Assert.DoesNotContain(slice.PostSummaryEntries, e => e.Id == msg1.Id || e.Id == msg2.Id);

        // TurnCompactionFactory summarizes long histories and invokes the durable checkpoint callback.
        string? persistedSummary = null;
        var summarizer = new ScriptedChatClient((_, _) =>
            new ChatResponse(new ChatMessage(ChatRole.Assistant, "Condensed summary of earlier steps.")));

        var messages = Enumerable.Range(1, 14)
            .Select(i => new ChatMessage(i % 2 == 1 ? ChatRole.User : ChatRole.Assistant, $"Message {i} with details"))
            .ToArray();

        var compacted = await TurnCompactionFactory.CompactMessagesAsync(
            messages,
            summarizerClient: summarizer,
            summarizeThresholdTokens: 50,
            summarizeMessageThreshold: 8,
            onSummaryPersisted: (summary, _) =>
            {
                persistedSummary = summary;
                return Task.CompletedTask;
            },
            ct: Ct);

        Assert.NotNull(persistedSummary);
        Assert.Contains("Condensed summary", persistedSummary, StringComparison.Ordinal);
        Assert.True(compacted.Count < messages.Length);

        // Model-window-aware & tool-schema-aware budget prevents 32k local GGUF models (e.g. LFM3 1.7B) from overflowing!
        var heavyTools = Enumerable.Range(1, 48)
            .Select(i => (AITool)AIFunctionFactory.Create(
                (string filePath, string symbolQuery, int maxDepth) => "ok",
                $"ino_workbench_heavy_tool_{i:00}",
                new string('D', 240)))
            .ToArray();
        var localResolved = new ResolvedModel(AiProvider.LlamaCpp, "lfm3-1.7b-uncensored", null, null, string.Empty, Abilities.Text | Abilities.Tools, null, null);
        var localDescriptor = new ModelDescriptor(
            "LlamaCpp",
            "lfm3-1.7b-uncensored",
            null,
            string.Empty,
            CapabilitySupport.Supported,
            CapabilitySupport.Unsupported,
            CapabilitySupport.Supported,
            ContextWindowTokens: 32_768);
        var budget = TurnCompactionFactory.CalculateBudget(
            localResolved,
            localDescriptor,
            instructions: new string('I', 4_500),
            activeTools: heavyTools);

        Assert.Equal(32_768, budget.ModelContextWindowTokens);
        Assert.True(budget.EstimatedNonHistoryOverheadTokens > 5_000);
        Assert.True(budget.AvailableHistoryWindowTokens + budget.EstimatedNonHistoryOverheadTokens < 32_768);
        Assert.True(budget.SummarizeThresholdTokens < budget.AvailableHistoryWindowTokens);
        Assert.Equal(1, budget.PreserveToolResultGroups);

        var clippedPayload = TurnCompactionFactory.ClipToolPayloadIfNeeded(new string('X', 25_000), budget.MaxToolResultChars);
        Assert.True(clippedPayload.Length <= budget.MaxToolResultChars + 128);
        Assert.Contains("compacted", clippedPayload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentAskExecutesNeuronContractToolsEnforcesAllowlistAndCoercesJsonSchema()
    {
        var step = 0;
        var client = new ScriptedChatClient((_, _) => step++ switch
        {
            0 => new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call-1", "focus_clear", new Dictionary<string, object?>()),
            ])),
            _ => new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"status":"focused","target":"tasks/board"}""")),
        });

        var brain = new BrainId("skill-owner");
        TestOS? osRef = null;
        var compiled = new CompiledTypes([typeof(IFocus).Assembly]);
        var observer = new StubObserver(compiled.Entries);

        var services = new ServiceCollection();
        services.AddOptions<AIOptions>();
        services.AddSingleton<IAiCredentials>(new FixedAiCredentials());
        services.AddSingleton<ModelCatalog>();
        services.AddSingleton<IChatClient>(client);
        services.AddSingleton<NeuronSurface>(_ => new NeuronSurface(
            osRef!.Proxies,
            observer,
            new NeuronTypeSearch(observer, [], null),
            callers: new EdgeCallerAmbient(osRef!.Edge)));
        services.AddSingleton(_ => osRef!.Edge);
        services.AddSingleton(_ => osRef!.Proxies);
        await using var sp = services.BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = sp;
        });
        osRef = os;
        os.Register<AgentAskNeuron>();
        os.Register<StubFocusNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));

        // Disallowed contract outside the universal baseline is rejected fail-closed.
        var deniedAsk = os.Get<IAgentAsk>(new NeuronId(brain, "ai.ask", "denied-1"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            deniedAsk.AskAgent(new AgentAskRequest(
                Prompt: "Read secrets",
                Contracts: ["DigitalBrain.Capabilities.Secrets.ISecretVault"]),
                Ct));

        var ask = os.Get<IAgentAsk>(new NeuronId(brain, "ai.ask", "focus-step-1"));
        var res = await ask.AskAgent(new AgentAskRequest(
            Prompt: "Focus the sprint board and return status JSON.",
            SpecialistHandle: "@scrum-master",
            Contracts: [typeof(IFocus).FullName!],
            ResponseSchemaJson: """{"type":"object","properties":{"status":{"type":"string"},"target":{"type":"string"}},"required":["status","target"]}"""),
            Ct);

        Assert.Equal("""{"status":"focused","target":"tasks/board"}""", res.Answer);
        Assert.Equal(["focus_clear"], res.ToolsCalled ?? []);
        Assert.True(StubFocusNeuron.ClearCalls > 0);

        // Idempotent replay under same neuron key does not invoke the model or tool again.
        var callsAfterFirst = step;
        var replay = await ask.AskAgent(new AgentAskRequest(Prompt: "Ignored on replay"), Ct);
        Assert.Equal(res.Answer, replay.Answer);
        Assert.Equal(callsAfterFirst, step);
    }

    [Fact]
    public async Task BrainMemoryNeuronUnifiesSingleHopTurnPackAndRollingDailyEpisode()
    {
        var brain = new BrainId("memory-owner");
        var services = new ServiceCollection()
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<IVectorMemoryIndex>(new LocalHybridVectorMemoryIndex())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brain;
            o.Services = services;
        });
        os.Register<MemoryNeuron>();
        os.Register<MemoryEntryNeuron>();
        os.Register<PersonalMemoryNeuron>();
        os.Register<WorkingMemoryNeuron>();
        os.Register<BrainMemoryNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        var brainMemory = os.Brain.Get<IBrainMemory>(IBrainMemory.DefaultKey);

        await brainMemory.RememberFactOrRule("Code Style", "Always run whitespace format before committing.", kind: "rule", scope: "owner", importance: 9, ct: Ct);
        await brainMemory.UpsertWorkingNote("user", "Prefers concise DDD architectures", Ct);

        // AssembleTurnPack/RecordSettledTurn are [Internal] orchestration operations: only in-cluster callers reach them.
        using (os.Edge.Enter(os.Edge.Module("test.memory", brain)))
        {
            await brainMemory.RecordSettledTurn("conv-1", "run-1", "ino", "I prefer clean DDD aggregates.", "Agreed, keeping aggregates cohesive.", "memory/bots/ino", ct: Ct);
            await brainMemory.RecordSettledTurn("conv-1", "run-2", "ino", "Let's also batch Cypher queries.", "Batched into single parameterized ANY query.", "memory/bots/ino", ct: Ct);
        }

        using (os.Edge.Enter(os.Edge.Module("test.memory", brain)))
        {
            var insidePack = await brainMemory.AssembleTurnPack("DDD aggregates Cypher", activeScope: "owner", limit: 8, ct: Ct);
            Assert.Contains(insidePack.StandingRules, static r => r.Contains("Always run whitespace format", StringComparison.Ordinal));
        }

        // Verify rolling daily episode produced ONE daily episode header for conv-1 instead of 2N per-turn grains.
        var headers = await os.Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey).ListEntries(ct: Ct);
        var dailyHeaders = headers.Where(static h => h.MemoryId.StartsWith("ep:daily-conv-1-", StringComparison.Ordinal)).ToArray();
        Assert.Single(dailyHeaders);
    }

    [Neuron("ino.focus")]
    private sealed class StubFocusNeuron : Neuron, IFocus
    {
        public static int ClearCalls;

        public Task<InoToolResult> Point(string target, FocusTone tone, string reason, FocusAction? action = null)
            => Task.FromResult(new InoToolResult(target));

        public Task<InoToolResult> Show(string target, string reason)
            => Task.FromResult(new InoToolResult($"shown:{target}"));

        public Task<InoToolResult> Clear()
        {
            Interlocked.Increment(ref ClearCalls);
            return Task.FromResult(new InoToolResult("cleared"));
        }
    }

    private sealed class ScriptedChatClient(Func<IEnumerable<ChatMessage>, ChatOptions?, ChatResponse> handler) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(handler(messages, options));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = handler(messages, options);
            foreach (var m in resp.Messages)
            {
                yield return new ChatResponseUpdate(m.Role, m.Contents);
            }
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class EdgeCallerAmbient(EdgeAuthority edge) : ICallerAmbient
    {
        public Caller? Current => edge.Current;
    }

    private sealed class StubObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class
            => AsyncEnumerable.Empty<BrainInstance>();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<BrainInstance>();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<System.Text.Json.JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<System.Text.Json.JsonElement?>(null);
    }
}
