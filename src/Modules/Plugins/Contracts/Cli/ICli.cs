using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Cli;

public sealed record CliCommandRequest(
    string Command,
    string[]? Arguments = null,
    string? WorkingDirectory = null,
    int TimeoutSeconds = 120,
    int MaxOutputChars = 131_072,
    string? StandardInput = null);

public sealed record CliCommandResult(
    string Command,
    int ExitCode,
    string StandardOutput,
    string StandardError,
    int ElapsedMs,
    bool Truncated)
{
    public bool Succeeded => ExitCode == 0;
}

[Signal("cli.command-finished")]
public sealed record CliCommandFinished(
    string Command,
    int ExitCode,
    int ElapsedMs,
    bool Succeeded) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ICli
{
    const string TypeName = "cli";

    [CallTimeout(300_000)]
    Task<CliCommandResult> Execute(CliCommandRequest request, CancellationToken ct = default);
}
