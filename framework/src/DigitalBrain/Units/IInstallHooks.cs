using DigitalBrain.Time;

namespace DigitalBrain.Units;

public interface IInstallHooks
{
    Task EnsureReactionEdges(NeuronId state, IReadOnlyList<Type> signals, CancellationToken ct);

    Task EnsureReactionEdges(NeuronId state, IReadOnlyList<Type> signals, IReadOnlyList<string> signalAliases, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signalAliases);
        return signalAliases.Count == 0
            ? EnsureReactionEdges(state, signals, ct)
            : throw new NotSupportedException($"{GetType().Name} does not route reactions by signal alias.");
    }

    Task RemoveReactionEdges(NeuronId state, CancellationToken ct);

    Task RegisterSchedules(NeuronId state, IReadOnlyList<Schedule> schedules, CancellationToken ct);

    Task UnregisterSchedules(NeuronId state, CancellationToken ct);
}
