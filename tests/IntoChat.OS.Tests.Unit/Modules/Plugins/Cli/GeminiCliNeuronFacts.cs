using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;

namespace IntoChat.OS.Modules.Cli.Tests.Unit;

public sealed class CliModuleOnTestOS : ModuleOnTestOSFacts<CliModule>
{
}

public sealed class GeminiCliNeuronFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void BuildPromptIncludesExpectedFlagsAndValidatesApprovalMode()
    {
        var args = GeminiCliArguments.BuildPrompt(new GeminiPromptRequest(
            "Summarize this repo",
            Model: "gemini-2.5-pro",
            ApprovalMode: "plan",
            ResumeSession: "latest",
            Sandbox: true));

        Assert.Equal(
            ["-p", "Summarize this repo", "-o", "json", "-m", "gemini-2.5-pro", "--approval-mode", "plan", "--resume", "latest", "--sandbox"],
            args);

        Assert.Throws<ArgumentException>(() => GeminiCliArguments.BuildPrompt(new GeminiPromptRequest("hi", ApprovalMode: "unsafe")));
    }

    [Fact]
    public void BuildSubcommandValidatesAllowlistAndNullEntries()
    {
        Assert.Equal(["mcp", "list"], GeminiCliArguments.BuildSubcommand("mcp", ["list"]));
        Assert.Equal(["extensions"], GeminiCliArguments.BuildSubcommand("extensions", null));
        Assert.Throws<ArgumentException>(() => GeminiCliArguments.BuildSubcommand("rm", ["-rf"]));
        Assert.Throws<ArgumentException>(() => GeminiCliArguments.BuildSubcommand("skills", [null!]));
    }

    [Fact]
    public void OutputParserExtractsJsonFieldsAndHandlesPrefixedLogsOrPlainText()
    {
        var rawJson = new CliCommandResult("gemini", 0, """{"response":"Hello from Gemini","session_id":"sess-42","model":"gemini-2.5-flash"}""", "", 120, false);
        var parsed = GeminiCliOutputParser.ParsePromptResult(rawJson, requestedModel: null);
        Assert.True(parsed.Succeeded);
        Assert.Equal("Hello from Gemini", parsed.Response);
        Assert.Equal("sess-42", parsed.SessionId);
        Assert.Equal("gemini-2.5-flash", parsed.Model);

        var prefixed = new CliCommandResult("gemini", 0, "Loaded cached credentials.\n{\"response\":\"Prefixed OK\",\"sessionId\":\"sess-99\"}\n", "", 85, false);
        var parsedPrefixed = GeminiCliOutputParser.ParsePromptResult(prefixed, requestedModel: "gemini-2.5-pro");
        Assert.Equal("Prefixed OK", parsedPrefixed.Response);
        Assert.Equal("sess-99", parsedPrefixed.SessionId);
        Assert.Equal("gemini-2.5-pro", parsedPrefixed.Model);

        var plain = new CliCommandResult("gemini", 1, "  plain fallback  ", "auth error", 15, false);
        var parsedPlain = GeminiCliOutputParser.ParsePromptResult(plain, requestedModel: null);
        Assert.False(parsedPlain.Succeeded);
        Assert.Equal("plain fallback", parsedPlain.Response);
        Assert.Null(parsedPlain.SessionId);
    }

    [Fact]
    public async Task GeminiCliNeuronExecutesPromptAndPublishesCliCommandFinishedSignal()
    {
        var executor = new StubCliExecutor(
            new CliCommandResult("gemini", 0, """{"response":"42","session_id":"s-1","model":"gemini-2.5-pro"}""", "", 77, false));
        var (neuron, context) = await CreateNeuronAsync(executor);

        var result = await neuron.Prompt(new GeminiPromptRequest("What is 6*7?", Model: "gemini-2.5-pro"), Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("42", result.Response);
        Assert.Equal("s-1", result.SessionId);
        Assert.Equal("gemini-2.5-pro", result.Model);
        Assert.NotNull(executor.LastRequest);
        Assert.Equal("gemini", executor.LastRequest!.Command);
        Assert.Equal(["-p", "What is 6*7?", "-o", "json", "-m", "gemini-2.5-pro"], executor.LastRequest.Arguments!);

        var finished = Assert.Single(context.Published.OfType<CliCommandFinished>());
        Assert.Equal("gemini", finished.Command);
        Assert.Equal(0, finished.ExitCode);
        Assert.Equal(77, finished.ElapsedMs);
        Assert.True(finished.Succeeded);
    }

    [Fact]
    public async Task GeminiCliNeuronSubcommandsAndListingDelegateThroughExecute()
    {
        var executor = new StubCliExecutor(new CliCommandResult("gemini", 0, "ok", "", 10, false));
        var (neuron, context) = await CreateNeuronAsync(executor);

        var models = await neuron.ListModels(Ct);
        Assert.True(models.Succeeded);
        Assert.Equal(["--list-models"], executor.LastRequest!.Arguments!);

        var sessions = await neuron.ListSessions(@"E:\repo", Ct);
        Assert.True(sessions.Succeeded);
        Assert.Equal(["--list-sessions"], executor.LastRequest!.Arguments!);
        Assert.Equal(@"E:\repo", executor.LastRequest.WorkingDirectory);

        var deleted = await neuron.DeleteSession("2", @"E:\repo", Ct);
        Assert.True(deleted.Succeeded);
        Assert.Equal(["--delete-session", "2"], executor.LastRequest!.Arguments!);

        var sub = await neuron.RunSubcommand("mcp", ["list"], ct: Ct);
        Assert.True(sub.Succeeded);
        Assert.Equal(["mcp", "list"], executor.LastRequest!.Arguments!);
        Assert.Equal(4, context.Published.OfType<CliCommandFinished>().Count());
    }

    private static async Task<(GeminiCliNeuron Neuron, FakeNeuronContext Context)> CreateNeuronAsync(ICliExecutor executor)
    {
        var neuron = new GeminiCliNeuron(executor);
        var context = new FakeNeuronContext(new NeuronId(new BrainId("owner"), IGeminiCli.TypeName, "default"));
        NeuronAttachment.Attach(neuron, context);
        await NeuronAttachment.Activate(neuron, Ct);
        return (neuron, context);
    }

    private sealed class StubCliExecutor(CliCommandResult result) : ICliExecutor
    {
        public CliCommandRequest? LastRequest { get; private set; }

        public Task<CliCommandResult> ExecuteAsync(CliCommandRequest request, CancellationToken ct = default)
        {
            LastRequest = request;
            return Task.FromResult(result);
        }
    }
}
