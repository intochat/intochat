using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;

namespace IntoChat.OS.Modules.Cli.Tests.Unit;

public sealed class CliModuleOnTestOS : ModuleOnTestOSFacts<CliModule>
{
}

public sealed class AntigravityAgentFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void BuildArgumentsIncludesExpectedFlagsAndOptionalConversation()
    {
        var args = AntigravityAgent.BuildArguments(
            new AgentTurn("Analyze Form1", Model: "gemini-2.5-pro", Effort: "low"),
            conversationId: "conv-123");

        Assert.Equal(
            ["-p", "Analyze Form1", "--output-format", "json", "--model", "gemini-2.5-pro", "--effort", "low", "--conversation", "conv-123"],
            args);

        Assert.Throws<ArgumentException>(() => AntigravityAgent.BuildArguments(new AgentTurn("   "), null));
    }

    [Theory]
    [InlineData("neon", null, "gemini-4-neon-low")]
    [InlineData("neon", "high", "gemini-4-neon-high")]
    [InlineData("carbon", null, "gemini-4-carbon-low")]
    [InlineData("carbon", "xhigh", "gemini-4-carbon-high")]
    [InlineData("helium", "medium", "gemini-helium-medium")]
    [InlineData("gemini-4-neon-xhigh", "low", "gemini-4-neon-xhigh")]
    public void NormalizeModelMapsShortNamesToExactAgyModelIds(string input, string? effort, string expected)
        => Assert.Equal(expected, AntigravityAgent.NormalizeModel(input, effort));

    [Theory]
    [InlineData("hydrogen")]
    [InlineData("gemini-hydrogen")]
    [InlineData("gemini-4-hydrogen-low")]
    public void NormalizeModelRejectsForbiddenHydrogenModels(string forbidden)
        => Assert.Throws<InvalidOperationException>(() => AntigravityAgent.NormalizeModel(forbidden, "low"));

    [Fact]
    public void AntigravityJsonParsesStandardFieldsPrefixedLogsAndRawFallback()
    {
        var json = new CliCommandResult("agy", 0, """{"result":"OK","conversation_id":"c-42","usage":{"input_tokens":120,"output_tokens":30,"total_tokens":150}}""", "", 150, false);
        var parsed = AntigravityJson.Parse(json);
        Assert.True(parsed.Succeeded);
        Assert.Equal("OK", parsed.Text);
        Assert.Equal("c-42", parsed.ConversationId);
        Assert.NotNull(parsed.Usage);
        Assert.Equal(120, parsed.Usage!.InputTokens);
        Assert.Equal(30, parsed.Usage.OutputTokens);
        Assert.Equal(150, parsed.Usage.TotalTokens);

        var prefixed = new CliCommandResult("agy", 0, "Loading workspace...\n{\"response\":\"Done\",\"conversationId\":\"c-99\"}\n", "", 95, false);
        var parsedPrefixed = AntigravityJson.Parse(prefixed);
        Assert.Equal("Done", parsedPrefixed.Text);
        Assert.Equal("c-99", parsedPrefixed.ConversationId);

        var raw = new CliCommandResult("agy", 1, "  plain error  ", "stderr msg", 20, false);
        var parsedRaw = AntigravityJson.Parse(raw);
        Assert.False(parsedRaw.Succeeded);
        Assert.Equal("plain error", parsedRaw.Text);
        Assert.Null(parsedRaw.ConversationId);
    }

    [Fact]
    public async Task LargePromptEnvelopeSwitchesToStreamJsonStdinToAvoidWin32CommandLineLimit()
    {
        var ndjson = """
            {"event":"init","conversation_id":"c-stream"}
            {"event":"result","result":{"conversation_id":"c-stream","status":"SUCCESS","response":"Streamed READY","usage":{"input_tokens":500,"output_tokens":10,"total_tokens":510}}}
            """;
        var cli = new StubCliExecutor(new CliCommandResult("agy", 0, ndjson, "", 140, false));
        var agent = new AntigravityAgent(cli);
        var bigPrompt = new string('x', AntigravityAgent.MaxInlinePromptChars + 256);

        var reply = await agent.RunTurnAsync(new AgentTurn(bigPrompt, Model: "gemini-4-neon-low", Effort: "low"), "c-stream", Ct);
        Assert.True(reply.Succeeded);
        Assert.Equal("Streamed READY", reply.Text);
        Assert.Equal("c-stream", reply.ConversationId);
        Assert.Contains("--input-format", cli.Requests[0].Arguments!);
        Assert.Contains("stream-json", cli.Requests[0].Arguments!);
        Assert.NotNull(cli.Requests[0].StandardInput);
        Assert.Contains("\"event\":\"user\"", cli.Requests[0].StandardInput!);
    }

    [Fact]
    public async Task AntigravityNeuronMaintainsConversationIdResetsSessionAndPublishesSignal()
    {
        var cli = new StubCliExecutor(
            new CliCommandResult("agy", 0, """{"result":"First reply","conversation_id":"conv-1"}""", "", 110, false),
            new CliCommandResult("agy", 0, """{"result":"Second reply","conversation_id":"conv-1"}""", "", 80, false),
            new CliCommandResult("agy", 0, """{"result":"Fresh reply","conversation_id":"conv-2"}""", "", 90, false));
        var agent = new AntigravityAgent(cli);
        var neuron = new AntigravityNeuron(agent);
        var context = new FakeNeuronContext(new NeuronId(new BrainId("owner"), IAntigravityAgent.TypeName, "default"));
        NeuronAttachment.Attach(neuron, context);
        await NeuronAttachment.Activate(neuron, Ct);

        var first = await neuron.Ask(new AgentTurn("Hello", Effort: "low"), Ct);
        Assert.Equal("First reply", first.Text);
        Assert.Equal("conv-1", first.ConversationId);
        Assert.DoesNotContain("--conversation", cli.Requests[0].Arguments!);

        var second = await neuron.Ask(new AgentTurn("Follow up"), Ct);
        Assert.Equal("Second reply", second.Text);
        Assert.Equal(["-p", "Follow up", "--output-format", "json", "--conversation", "conv-1"], cli.Requests[1].Arguments!);

        await neuron.ResetSession(Ct);
        var third = await neuron.Ask(new AgentTurn("New topic"), Ct);
        Assert.Equal("Fresh reply", third.Text);
        Assert.Equal("conv-2", third.ConversationId);
        Assert.DoesNotContain("--conversation", cli.Requests[2].Arguments!);

        var signals = context.Published.OfType<ExternalAgentReplied>().ToArray();
        Assert.Equal(3, signals.Length);
        Assert.Equal("antigravity", signals[0].Agent);
        Assert.Equal("conv-1", signals[0].ConversationId);
        Assert.True(signals[0].Succeeded);
        Assert.Equal("conv-2", signals[2].ConversationId);
    }

    private sealed class StubCliExecutor(params CliCommandResult[] results) : ICliExecutor
    {
        private readonly Queue<CliCommandResult> _queue = new(results);
        public List<CliCommandRequest> Requests { get; } = [];

        public Task<CliCommandResult> ExecuteAsync(CliCommandRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return Task.FromResult(_queue.Dequeue());
        }
    }
}
