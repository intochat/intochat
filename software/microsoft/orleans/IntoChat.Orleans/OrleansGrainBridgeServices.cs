using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Host.Runtime;
using IntoChat.Invocation;

namespace IntoChat.Orleans;

internal sealed class OrleansGrainSignalSink(
    ISignalStream? signalStream = null,
    HostInMemoryHeldSynapses? heldSynapses = null) : IGrainSignalSink
{
    public async Task PublishAsync(NeuronId source, Signal signal, bool ephemeral = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var impulse = new Impulse<Signal>(CauseId.New(), source, signal);
        if (!ephemeral && heldSynapses is not null)
        {
            heldSynapses.Record(source.Brain, impulse);
        }

        if (signalStream is not null)
        {
            await signalStream.PublishAsync(source.Brain, impulse, ct).ConfigureAwait(false);
        }
    }
}

internal sealed class OrleansGrainBrainResolver(
    OrleansBrainFactory factory,
    IServiceProvider services) : IGrainBrainResolver
{
    public IBrain ResolveBrain(BrainId brainId)
    {
        var brain = factory.CreateBrain(brainId);
        ContractGrainBridge.BindBrain(brain, services);
        return brain;
    }
}
