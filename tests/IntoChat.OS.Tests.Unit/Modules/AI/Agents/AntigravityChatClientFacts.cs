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
        Assert.Contains("Hello Neon", stub.LastTurn!.Prompt, StringComparison.Ordinal);
        Assert.Contains("sys", stub.LastTurn.Prompt, StringComparison.Ordinal);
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

    [Fact]
    public async Task GetResponseAsyncRecoversToolCallFromNeonOutputAndRejectsHydrogen()
    {
        var tool = AIFunctionFactory.Create((string symbol) => $"found:{symbol}", "codegraph_explore", "Explore symbols in codebase");
        var stub = new StubAntigravityAgent(new AgentReply("<tool_call>{\"name\":\"codegraph_explore\",\"arguments\":{\"symbol\":\"TurnPlan\"}}</tool_call>", "conv-9", 0, "", 90));
        using var client = new AntigravityChatClient(stub, "gemini-4-neon-low", "low");

        var resp = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Inspect TurnPlan")],
            new ChatOptions { Instructions = "[Graph B Orientation]", Tools = [tool] },
            Ct);

        Assert.Contains("codegraph_explore", stub.LastTurn!.Prompt, StringComparison.Ordinal);
        Assert.Contains("[Graph B Orientation]", stub.LastTurn.Prompt, StringComparison.Ordinal);
        var call = Assert.Single(resp.Messages[0].Contents.OfType<FunctionCallContent>());
        Assert.Equal("codegraph_explore", call.Name);
        Assert.Equal(ChatFinishReason.ToolCalls, resp.FinishReason);

        using var forbidden = new AntigravityChatClient(stub, "gemini-4-hydrogen-low", "low");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            forbidden.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")], cancellationToken: Ct));
    }

    [Fact]
    public async Task WarmContinuationSendsDeltaOnlyEnvelopeAndRecoversBatchedToolCalls()
    {
        var readTool = AIFunctionFactory.Create((string relativePath) => $"text:{relativePath}", "ino_workbench_read_file", "Read a file");
        var listTool = AIFunctionFactory.Create(() => "[]", "ino_workbench_list_worktrees", "List worktrees");
        var diagTool = AIFunctionFactory.Create(() => "[]", "ino_workbench_roslyn_diagnostics", "Diagnostics");

        var firstReply = new AgentReply(
            "<tool_call>{\"name\":\"ino_workbench_read_file\",\"arguments\":{\"relativePath\":\"A.cs\"}}</tool_call>\n" +
            "<tool_call>{\"name\":\"ino_workbench_read_file\",\"arguments\":{\"relativePath\":\"B.cs\"}}</tool_call>",
            "conv-warm-1", 0, "", 120);
        var secondReply = new AgentReply("Both files inspected cleanly.", "conv-warm-1", 0, "", 85);
        var seqStub = new SequenceAntigravityAgent(firstReply, secondReply);
        using var client = new AntigravityChatClient(seqStub, "gemini-4-neon-low", "low");

        var baseInstructions = "[System Orientation Block — Must Not Repeat On Warm Step 2]";
        var step1Messages = new List<ChatMessage> { new(ChatRole.User, "Read A.cs and B.cs in parallel") };
        var step1Opts = new ChatOptions { Instructions = baseInstructions, Tools = [readTool, listTool] };
        var r1 = await client.GetResponseAsync(step1Messages, step1Opts, Ct);

        var step1Calls = r1.Messages[0].Contents.OfType<FunctionCallContent>().ToArray();
        Assert.Equal(2, step1Calls.Length);
        Assert.Contains(baseInstructions, seqStub.Prompts[0], StringComparison.Ordinal);
        Assert.Contains("ino_workbench_read_file", seqStub.Prompts[0], StringComparison.Ordinal);
        Assert.Contains("ino_workbench_list_worktrees", seqStub.Prompts[0], StringComparison.Ordinal);

        var toolResultMsg = new ChatMessage(ChatRole.Tool,
        [
            new FunctionResultContent(step1Calls[0].CallId, "class A {}"),
            new FunctionResultContent(step1Calls[1].CallId, "class B {}"),
        ]);
        var step2Messages = new List<ChatMessage>(step1Messages) { r1.Messages[0], toolResultMsg };
        var step2Opts = new ChatOptions { Instructions = baseInstructions, Tools = [readTool, listTool, diagTool] };
        var r2 = await client.GetResponseAsync(step2Messages, step2Opts, Ct);

        Assert.Equal("Both files inspected cleanly.", r2.Text);
        Assert.DoesNotContain(baseInstructions, seqStub.Prompts[1], StringComparison.Ordinal);
        Assert.DoesNotContain("ino_workbench_list_worktrees", seqStub.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("ino_workbench_roslyn_diagnostics", seqStub.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("class A {}", seqStub.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("class B {}", seqStub.Prompts[1], StringComparison.Ordinal);
    }

    private sealed class SequenceAntigravityAgent(params AgentReply[] replies) : IAntigravityAgent
    {
        private int _idx;
        public List<string> Prompts { get; } = [];

        public Task<AgentReply> Ask(AgentTurn turn, CancellationToken ct = default)
        {
            Prompts.Add(turn.Prompt);
            var reply = replies[Math.Min(_idx++, replies.Length - 1)];
            return Task.FromResult(reply);
        }

        public Task<AgentReply> AskPrompt(string prompt, string? model = null, string? effort = null, string? workingDirectory = null, CancellationToken ct = default)
            => Ask(new AgentTurn(prompt, model, effort, workingDirectory), ct);

        public Task ResetSession(CancellationToken ct = default) => Task.CompletedTask;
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
