using DigitalBrain;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Cli;

[GenerateSerializer, Alias("cli.gemini-state")]
public sealed record GeminiCliState : CliNeuronState
{
    [Id(10)] public string? LastSessionId { get; set; }
    [Id(11)] public string? LastModel { get; set; }
}

[Neuron(IGeminiCli.TypeName, State = "cli.gemini")]
public sealed partial class GeminiCliNeuron(ICliExecutor executor) : CliNeuron<GeminiCliState>(executor), IGeminiCli
{
    public async Task<GeminiPromptResult> Prompt(GeminiPromptRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var args = GeminiCliArguments.BuildPrompt(request);
        var raw = await Execute(
            new CliCommandRequest(GeminiCliArguments.BinaryName, args, request.WorkingDirectory, request.TimeoutSeconds),
            ct).ConfigureAwait(true);

        var parsed = GeminiCliOutputParser.ParsePromptResult(raw, request.Model);
        if (parsed.SessionId is not null || parsed.Model is not null)
        {
            await Store(State with
            {
                LastSessionId = parsed.SessionId ?? State.LastSessionId,
                LastModel = parsed.Model ?? State.LastModel,
            }).ConfigureAwait(true);
        }

        return parsed;
    }

    public Task<CliCommandResult> ListModels(CancellationToken ct = default)
        => Execute(new CliCommandRequest(GeminiCliArguments.BinaryName, GeminiCliArguments.BuildListModels(), TimeoutSeconds: 60), ct);

    public Task<CliCommandResult> ListSessions(string? workingDirectory = null, CancellationToken ct = default)
        => Execute(new CliCommandRequest(GeminiCliArguments.BinaryName, GeminiCliArguments.BuildListSessions(), workingDirectory, TimeoutSeconds: 60), ct);

    public Task<CliCommandResult> DeleteSession(string sessionIndex, string? workingDirectory = null, CancellationToken ct = default)
        => Execute(new CliCommandRequest(GeminiCliArguments.BinaryName, GeminiCliArguments.BuildDeleteSession(sessionIndex), workingDirectory, TimeoutSeconds: 60), ct);

    public Task<CliCommandResult> RunSubcommand(string subcommand, string[]? arguments = null, string? workingDirectory = null, CancellationToken ct = default)
        => Execute(new CliCommandRequest(GeminiCliArguments.BinaryName, GeminiCliArguments.BuildSubcommand(subcommand, arguments), workingDirectory, TimeoutSeconds: 120), ct);
}
