using Orleans;
using Orleans.Concurrency;

namespace DigitalBrain;

public interface INeuron : IGrainWithStringKey
{
    [OneWay]
    Task Fire(Impulse<Signal> impulse);

    [AlwaysInterleave]
    IAsyncEnumerable<Impulse<Signal>> Propagate(Impulse<Signal> impulse, CancellationToken ct = default);

    Task Connect(SynapseEdge synapse, CancellationToken ct = default);

    Task Disconnect(SynapseId id, CancellationToken ct = default);

    [ReadOnly]
    ValueTask<SynapseEdge[]> Synapses();

    Task Reinforce(CauseId cause, Outcome outcome, CancellationToken ct = default);
}
