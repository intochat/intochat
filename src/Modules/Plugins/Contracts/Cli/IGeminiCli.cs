using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Cli;

public sealed record GeminiPromptRequest(
    string Prompt,
    string? Model = null,
    string? WorkingDirectory = null,
    string? ApprovalMode = null,
    string? ResumeSession = null,
    bool Sandbox = false,
    int TimeoutSeconds = 180);

public sealed record GeminiPromptResult(
    string Response,
    string? SessionId,
    string? Model,
    int ExitCode,
    string RawOutput,
    string StandardError,
    int ElapsedMs)
{
    public bool Succeeded => ExitCode == 0;
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IGeminiCli : ICli
{
    new const string TypeName = "gemini-cli";

    [CallTimeout(300_000)]
    Task<GeminiPromptResult> Prompt(GeminiPromptRequest request, CancellationToken ct = default);

    [CallTimeout(60_000)]
    Task<CliCommandResult> ListModels(CancellationToken ct = default);

    [CallTimeout(60_000)]
    Task<CliCommandResult> ListSessions(string? workingDirectory = null, CancellationToken ct = default);

    [CallTimeout(60_000)]
    Task<CliCommandResult> DeleteSession(string sessionIndex, string? workingDirectory = null, CancellationToken ct = default);

    [CallTimeout(120_000)]
    Task<CliCommandResult> RunSubcommand(string subcommand, string[]? arguments = null, string? workingDirectory = null, CancellationToken ct = default);
}
