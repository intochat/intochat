using DigitalBrain;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Cli;

[GenerateSerializer, Alias("cli.neuron-state")]
public record CliNeuronState
{
    [Id(0)] public string? LastCommand { get; set; }
    [Id(1)] public int? LastExitCode { get; set; }
    [Id(2)] public int LastElapsedMs { get; set; }
    [Id(3)] public DateTimeOffset? LastExecutedAt { get; set; }
}

public abstract class CliNeuron<TState>(ICliExecutor executor) : Neuron<TState>, ICli
    where TState : CliNeuronState, new()
{
    private readonly ICliExecutor _executor = executor ?? throw new ArgumentNullException(nameof(executor));

    public async Task<CliCommandResult> Execute(CliCommandRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await _executor.ExecuteAsync(request, ct).ConfigureAwait(true);
        var next = State with
        {
            LastCommand = result.Command,
            LastExitCode = result.ExitCode,
            LastElapsedMs = result.ElapsedMs,
            LastExecutedAt = Context?.Time.GetUtcNow() ?? DateTimeOffset.UtcNow,
        };
        await Save(next, new CliCommandFinished(result.Command, result.ExitCode, result.ElapsedMs, result.Succeeded)).ConfigureAwait(true);
        return result;
    }
}
