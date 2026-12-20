using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Cli;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Tests.Unit.Agents;

public sealed class ExternalAgentTurnDispatcherFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunAntigravityAsyncRoutesToPerConversationNeuronAndEmitsTurnEvents()
    {
        var stubAgent = new StubAntigravityAgent(new AgentReply("OK from Neon", "conv-7", 0, "", 250));
        var proxies = new StubNeuronProxies(stubAgent);
        var services = new ServiceCollection().AddSingleton<INeuronProxies>(proxies).BuildServiceProvider();
        var plan = new TurnPlan("run-1", "owner/chat/thread-42", "owner", [], null, new AiMessage("user", [new AiText("Hello Neon")]), "", [], null, null, 1, false);
        var resolved = new ResolvedModel(AiProvider.Antigravity, "gemini-4-neon-low", null, null, "cli://agy", Abilities.Text | Abilities.Tools | Abilities.Reasoning, "low", null);

        var events = new List<AgentTurnEvent>();
        await foreach (var ev in ExternalAgentTurnDispatcher.RunAntigravityAsync(services, new BrainId("owner"), plan, resolved, Ct))
        {
            events.Add(ev);
        }

        Assert.Equal(new NeuronId(new BrainId("owner"), IAntigravityAgent.TypeName, "agent/antigravity/owner/chat/thread-42"), proxies.RequestedId);
        Assert.NotNull(stubAgent.LastTurn);
        Assert.Equal("Hello Neon", stubAgent.LastTurn!.Prompt);
        Assert.Equal("gemini-4-neon-low", stubAgent.LastTurn.Model);
        Assert.Equal("low", stubAgent.LastTurn.Effort);

        var chunk = Assert.Single(events.OfType<AgentTurnEvent.TextChunk>());
        Assert.Equal("OK from Neon", chunk.Content);
        var completed = Assert.Single(events.OfType<AgentTurnEvent.Completed>());
        Assert.Equal("OK from Neon", Assert.IsType<AiText>(Assert.Single(Assert.Single(completed.Messages).Content)).Text);
        Assert.Single(events.OfType<AgentTurnEvent.Finished>());
    }

    [Fact]
    public async Task RunAntigravityAsyncEmitsTurnFailedOnNonZeroExit()
    {
        var stubAgent = new StubAntigravityAgent(new AgentReply("", null, 1, "agy auth required", 40));
        var proxies = new StubNeuronProxies(stubAgent);
        var services = new ServiceCollection().AddSingleton<INeuronProxies>(proxies).BuildServiceProvider();
        var plan = new TurnPlan("run-2", "owner/chat/thread-99", "owner", [], null, new AiMessage("user", [new AiText("Hi")]), "", [], null, null, 1, false);
        var resolved = new ResolvedModel(AiProvider.Antigravity, "gemini-4-carbon-low", null, null, "cli://agy", Abilities.Text | Abilities.Tools | Abilities.Reasoning, null, null);

        var events = new List<AgentTurnEvent>();
        await foreach (var ev in ExternalAgentTurnDispatcher.RunAntigravityAsync(services, new BrainId("owner"), plan, resolved, Ct))
        {
            events.Add(ev);
        }

        var failed = Assert.Single(events.OfType<AgentTurnEvent.TurnFailed>());
        Assert.Equal("agy auth required", failed.Message);
        Assert.Equal(AgentFailure.ProviderUnavailable, failed.Failure);
        Assert.Empty(events.OfType<AgentTurnEvent.Completed>());
    }

    [Fact]
    public void ModelDecisionPolicyResolvesAntigravityWithoutHostedProviderSettings()
    {
        var readiness = new ProviderReadiness(
            [AiProvider.Antigravity],
            TypeSafeReady: false,
            HasHostChatClient: false);
        var decision = ModelDecisionPolicy.Resolve(
            ModelRole.Chat,
            new ModelSelection(Model: "gemini-4-neon-low"),
            hasTools: true,
            new AIOptions(),
            LocalRuntimeSnapshot.Empty,
            readiness);

        Assert.NotNull(decision.Model);
        Assert.Equal(AiProvider.Antigravity, decision.Model!.Provider);
        Assert.Equal("gemini-4-neon-low", decision.Model.Model);
        Assert.Equal("cli://antigravity", decision.Model.Endpoint);
        Assert.True(AntigravityTurnExecutor.Instance.CanExecute(decision.Model));

        var ollamaModel = new ResolvedModel(AiProvider.Ollama, "qwen3", null, null, "http://127.0.0.1:11434", Abilities.Text, null, null);
        Assert.False(AntigravityTurnExecutor.Instance.CanExecute(ollamaModel));
    }

    private sealed class StubAntigravityAgent(AgentReply reply) : IAntigravityAgent
    {
        public AgentTurn? LastTurn { get; private set; }

        public Task<AgentReply> Ask(AgentTurn turn, CancellationToken ct = default)
        {
            LastTurn = turn;
            return Task.FromResult(reply);
        }

        public Task<AgentReply> AskPrompt(string prompt, string? model = null, string? effort = null, string? workingDirectory = null, CancellationToken ct = default)
            => Ask(new AgentTurn(prompt, model, effort, workingDirectory), ct);

        public Task ResetSession(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StubNeuronProxies(IAntigravityAgent agent) : INeuronProxies
    {
        public NeuronId? RequestedId { get; private set; }

        public T Get<T>(NeuronId id) where T : class
        {
            RequestedId = id;
            return (T)(object)agent;
        }
    }
}
