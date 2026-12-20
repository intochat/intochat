using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Cli;
using Microsoft.Extensions.AI;
using CliAgentUsage = IntoChat.OS.Modules.Cli.AgentUsage;

namespace IntoChat.OS.Modules.AI.Tests.Unit.Agents;

public sealed class AntigravityChatClientFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetResponseAsyncDelegatesLastUserPromptAndMapsUsageDetails()
    {
        var stub = new StubAntigravityAgent(new AgentReply("OK from Neon", "conv-7", 0, "", 250, new CliAgentUsage(100, 25, 125)));
        using var client = new AntigravityChatClient(stub, "gemini-4-neon-low", "low");

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.System, "sys"), new ChatMessage(ChatRole.User, "Hello Neon")],
            cancellationToken: Ct);

        Assert.NotNull(stub.LastTurn);
        Assert.Equal("Hello Neon", stub.LastTurn!.Prompt);
        Assert.Equal("gemini-4-neon-low", stub.LastTurn.Model);
        Assert.Equal("low", stub.LastTurn.Effort);
        Assert.Equal("OK from Neon", response.Text);
        Assert.Null(response.ConversationId);
        Assert.NotNull(response.Usage);
        Assert.Equal(100, response.Usage!.InputTokenCount);
        Assert.Equal(25, response.Usage.OutputTokenCount);
        Assert.Equal(125, response.Usage.TotalTokenCount);
    }

    [Fact]
    public async Task GetStreamingResponseAsyncYieldsUpdatesAndThrowsOnNonZeroExit()
    {
        var okStub = new StubAntigravityAgent(new AgentReply("Streamed OK", "conv-8", 0, "", 120));
        using var okClient = new AntigravityChatClient(okStub, "gemini-4-carbon-low");

        var chunks = new List<string>();
        await foreach (var update in okClient.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Hi")], cancellationToken: Ct))
        {
            if (!string.IsNullOrEmpty(update.Text)) { chunks.Add(update.Text); }
        }

        Assert.Equal("Streamed OK", string.Concat(chunks));

        var errStub = new StubAntigravityAgent(new AgentReply("", null, 1, "agy auth required", 40));
        using var errClient = new AntigravityChatClient(errStub, "gemini-4-carbon-low");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            errClient.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")], cancellationToken: Ct));
        Assert.Contains("agy auth required", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ModelDecisionPolicyResolvesAntigravityWithoutHostedProviderSettings()
    {
        var readiness = new ProviderReadiness(
            [AiProvider.Antigravity],
            TypeSafeReady: false,
            HasHostChatClient: false);
        var decision = ModelDecisionPolicy.Decide(
            ModelRole.Chat,
            new ModelSelection(Model: "gemini-4-neon-low"),
            person: null,
            new AIOptions(),
            topology: null,
            LocalRuntimeSnapshot.Empty,
            readiness,
            requiresTools: true);

        Assert.NotNull(decision.Model);
        Assert.Equal(AiProvider.Antigravity, decision.Model!.Provider);
        Assert.Equal("gemini-4-neon-low", decision.Model.Model);
        Assert.Equal("cli://antigravity", decision.Model.Endpoint);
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
}
