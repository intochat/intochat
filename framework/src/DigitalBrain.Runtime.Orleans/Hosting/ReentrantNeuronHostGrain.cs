using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Placement;
using Orleans;

using OrleansSdk = Orleans;
namespace DigitalBrain.Runtime.Orleans.Hosting;

[GrainType("neuron.host.reentrant"), BrainAffinePlacement, OrleansSdk.Concurrency.Reentrant]
internal sealed class ReentrantNeuronHostGrain(NeuronTypeRegistry types, IGrainFactory grains) : NeuronHostGrainBase(types, grains)
{
    protected override string GrainTypeName => NeuronTypeRegistry.ReentrantGrainType;
}
