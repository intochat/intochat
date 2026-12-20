using DigitalBrain.Kernel;
using DigitalBrain.Time;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

internal sealed class TestInstallHooks(TestOS os) : IInstallHooks
{
    private const string TimeType = "time";

    public Task EnsureReactionEdges(NeuronId state, IReadOnlyList<Type> signals, CancellationToken ct) => EnsureReactionEdges(state, signals, [], ct);

    public async Task EnsureReactionEdges(NeuronId state, IReadOnlyList<Type> signals, IReadOnlyList<string> signalAliases, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signals);
        ArgumentNullException.ThrowIfNull(signalAliases);
        if (signals.Count == 0 && signalAliases.Count == 0) { return; }
        var host = await os.HostAsync(state).ConfigureAwait(false);
        await os.Delivery.EnsureBrainWide(host, [.. signals], exact: true, aliases: signalAliases).ConfigureAwait(false);
    }

    public Task RemoveReactionEdges(NeuronId state, CancellationToken ct)
        => os.Delivery.Remove(state, SynapseRegistry.BrainWideOf(state.Brain));

    public Task RegisterSchedules(NeuronId state, IReadOnlyList<Schedule> schedules, CancellationToken ct)
        => ScheduleDiff.Apply(Time(state.Brain), state.Type, schedules, ct);

    public Task UnregisterSchedules(NeuronId state, CancellationToken ct) => Time(state.Brain).Unregister(state.Type, ct);

    private ITime Time(BrainId brain) => os.Get<ITime>(new NeuronId(brain, TimeType, "default"));
}
