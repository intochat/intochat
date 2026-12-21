using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Confirmation;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Agents;

public sealed class M3AgentTurnLoopFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AgentTurnLoop_PassesToolsAndEnvironmentToHostModel()
    {
        ChatOptions? seenOptions = null;
        var fakeClient = new ScriptedClient(opts =>
        {
            seenOptions = opts;
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "done"));
        });
        var tool = AIFunctionFactory.Create(static () => "ok", "files_write");
        var services = BuildServices(fakeClient, new AIOptions(), localRuntime: null);
        var plan = BuildPlan("owner/conv/1", "save a note", model: null, [tool]);
        var provider = new ResonanceContextProvider(new ResonanceTurnContext(new BrainId("owner"), "r1", "owner/conv/1", "save a note", ScopedServices: services));

        var events = await CollectAsync(new AgentTurnLoop(services).Run(plan, provider, Ct));
        Assert.Contains(events, static e => e is AgentTurnEvent.Completed);
        Assert.NotNull(seenOptions?.Tools);
        Assert.Contains(seenOptions!.Tools!.OfType<AIFunction>(), static t => t.Name == "files_write");
        Assert.Contains("<environment>", seenOptions.Instructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentTurnLoop_MountsToolCallRecoveryChatClientForLocalOllamaProvider()
    {
        var toolRan = false;
        var calls = 0;
        var ollamaClient = new ScriptedClient(_ => ++calls == 1
            ? new ChatResponse(new ChatMessage(ChatRole.Assistant, "<tool_call>{\"name\":\"ping_local\",\"arguments\":{}}</tool_call>"))
            : new ChatResponse(new ChatMessage(ChatRole.Assistant, "recovered")));
        var runtime = new FakeOllamaRuntime(ollamaClient, "qwen3-custom:14b");
        var pingTool = AIFunctionFactory.Create(() => { toolRan = true; return "pong"; }, "ping_local");
        var aiOptions = new AIOptions();
        var services = BuildServices(ollamaClient, aiOptions, runtime);
        var plan = BuildPlan("owner/conv/2", "ping local tool", new ModelSelection("ollama/qwen3-custom:14b"), [pingTool]);

        var events = await CollectAsync(new AgentTurnLoop(services).Run(plan, resonanceProvider: null, Ct));
        Assert.True(toolRan);
        Assert.Contains(events, static e => e is AgentTurnEvent.ToolCompleted tc && tc.Name == "ping_local");
    }

    [Fact]
    public async Task RootConsentElevation_RejectsNullApproverMutatingReadOnlyAndReturnsConfinementDeniedPayload()
    {
        var card = RootConsentElevation.BuildApprovalCard("p1", @"E:\work", "fs_write");
        Assert.Equal(2, card.Options.Length);
        Assert.DoesNotContain(card.Options, static o => o.Contains("read-only", StringComparison.OrdinalIgnoreCase));

        var stateRoot = PathConfinement.Normalize(Path.Combine(Path.GetTempPath(), "m3-sov-" + Guid.NewGuid().ToString("N")[..6]));
        var sovServices = new ServiceCollection()
            .AddSingleton(new SovereignHome(SovereignPersistenceMode.PortableStateful, stateRoot, false, MasterKeyCustodyKind.File))
            .AddSingleton<IConfirmations>(new FixedResultConfirmations(new ConfirmationResult("p", ConfirmationOutcome.Approved, ConfirmationDenyReason.None, false) { Approver = null, SelectedOptionIndex = 0 }))
            .BuildServiceProvider();
        Assert.True(RootConsentElevation.IsHardDeniedPath(Path.Combine(stateRoot, "brain.vault.db"), sovServices));

        var fn = AIFunctionFactory.Create(static string (string path) => throw new ConfinementDenied(ConfinementReason.Outside), "fs_write");
        var ctx = new FunctionInvocationContext { Function = fn, CallContent = new FunctionCallContent("c1", "fs_write", new Dictionary<string, object?> { ["path"] = @"E:\other\x.txt" }), Arguments = new AIFunctionArguments { ["path"] = @"E:\other\x.txt" } };
        var plan = BuildPlan("owner/conv/3", "write file", null, [fn]);
        var emitted = new List<AgentTurnEvent>();
        var res = await RootConsentElevation.ExecuteWithRootConsentAsync(ctx, ctx.CallContent, plan, null, false, sovServices, (ev, _) => { emitted.Add(ev); return Task.CompletedTask; }, Ct);
        Assert.Null(res.Fault);
        Assert.Contains("\"confinement_denied\"", res.Serialized, StringComparison.Ordinal);
        Assert.Single(emitted);
    }

    [Fact]
    public async Task ToolApproval_RejectsApprovalWithoutHumanApprover()
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfirmations>(new FixedResultConfirmations(new ConfirmationResult("t", ConfirmationOutcome.Approved, ConfirmationDenyReason.None, false) { Approver = null, SelectedOptionIndex = 1 }))
            .BuildServiceProvider();
        var call = new FunctionCallContent("c2", "fs_write", new Dictionary<string, object?> { ["path"] = "a.txt" });
        Assert.False(await ToolApproval.TryAuthorizeTierTwoAsync(services, "owner", "conv-null-approver", call, new AIFunctionArguments { ["path"] = "a.txt" }, Ct));
    }

    private static ServiceProvider BuildServices(IChatClient hostClient, AIOptions aiOptions, ILocalRuntime? localRuntime)
    {
        var sc = new ServiceCollection()
            .AddSingleton(hostClient)
            .AddSingleton(Options.Create(aiOptions))
            .AddSingleton<IAiCredentials, EmptyCredentials>()
            .AddSingleton<INeuronProxies>(new EmptyProxies())
            .AddSingleton<IToolEnvironmentProbe>(new StubProbe())
            .AddSingleton<IOptionsMonitor<AIOptions>>(new StaticOptionsMonitor<AIOptions>(aiOptions))
            .AddSingleton<ModelCatalog>();
        if (localRuntime is not null) { sc.AddSingleton(localRuntime); }
        return sc.BuildServiceProvider();
    }

    private static TurnPlan BuildPlan(string conv, string text, ModelSelection? model, AIFunction[] onlyTools)
        => new("owner", conv, "r1", [], null, new AiMessage("user", [new AiText(text)]), "help", [], model, null, 8, false) { OnlyTools = onlyTools };

    private static async Task<List<AgentTurnEvent>> CollectAsync(IAsyncEnumerable<AgentTurnEvent> stream)
    {
        var list = new List<AgentTurnEvent>();
        await foreach (var ev in stream) { list.Add(ev); }
        return list;
    }

    private sealed class ScriptedClient(Func<ChatOptions?, ChatResponse> respond) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default)
            => Task.FromResult(respond(options));
        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            foreach (var u in respond(options).ToChatResponseUpdates()) { yield return u; }
            await Task.CompletedTask;
        }
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeOllamaRuntime(IChatClient client, string tag) : ILocalRuntime
    {
        public RuntimeId Id => RuntimeId.Ollama;
        public Task<RuntimeStatus> Probe(CancellationToken ct) => Task.FromResult(new RuntimeStatus(RuntimeId.Ollama, true, "0.6.0", null));
        public IAsyncEnumerable<ModelCard> Catalog(CancellationToken ct) => EmptyAsync<ModelCard>();
        public async IAsyncEnumerable<ModelCard> Installed([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            yield return new ModelCard(new ModelId(tag), AiProvider.Ollama, "qwen3", tag, Where.Device, Abilities.Text | Abilities.Tools, Tier.Balanced);
            await Task.CompletedTask;
        }
        public IAsyncEnumerable<InstallProgress> Install(ModelId id, CancellationToken ct) => EmptyAsync<InstallProgress>();
        private static async IAsyncEnumerable<T> EmptyAsync<T>() { await Task.CompletedTask; yield break; }
        public Task Remove(ModelId id, CancellationToken ct) => Task.CompletedTask;
        public IChatClient Chat(ModelId id) => client;
    }

    private sealed class StubProbe : IToolEnvironmentProbe
    {
        public Task<ToolEnvironmentSnapshot> ProbeAsync(string brainId, CancellationToken ct = default)
            => Task.FromResult(new ToolEnvironmentSnapshot("Windows", "X64", "pwsh", [], [], DateTimeOffset.UtcNow));
        public void InvalidateCache(string? brainId = null) { }
    }

    private sealed class EmptyProxies : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => throw new InvalidOperationException("No neuron proxy in unit test.");
    }

    private sealed class EmptyCredentials : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken ct = default)
            => Task.FromResult(new IntegrationSnapshot { IntegrationId = integrationId, Status = IntegrationStatus.Unconfigured });
        public Task<long> GenerationOf(string integrationId, CancellationToken ct = default) => Task.FromResult(0L);
        public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private sealed class FixedResultConfirmations(ConfirmationResult result) : IConfirmations
    {
        public ConfirmationPolicy Policy => ConfirmationPolicy.Always;
        public Task<ConfirmationResult> Confirm(ConfirmationPlan plan, CancellationToken ct = default) => Task.FromResult(result);
        public Task Resolve(string planId, bool approve, CancellationToken ct = default) => Task.CompletedTask;
        public Task ResolveOption(string planId, int optionIndex, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
