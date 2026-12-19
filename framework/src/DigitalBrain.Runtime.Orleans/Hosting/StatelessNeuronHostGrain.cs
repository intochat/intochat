using DigitalBrain.Neurons;
using Orleans;
using Orleans.Concurrency;

namespace DigitalBrain.Runtime.Orleans.Hosting;

[GrainType("neuron.host.stateless"), StatelessWorker]
internal sealed class StatelessNeuronHostGrain(NeuronTypeRegistry types, IGrainFactory grains) : NeuronHostGrainBase(types, grains)
{
    protected override string GrainTypeName => NeuronTypeRegistry.StatelessGrainType;
}
