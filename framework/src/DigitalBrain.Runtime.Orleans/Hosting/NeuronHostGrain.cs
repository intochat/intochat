using DigitalBrain.Runtime.Orleans.Placement;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Hosting;

[GrainType("neuron.host"), BrainAffinePlacement]
internal sealed class NeuronHostGrain(NeuronTypeRegistry types, IGrainFactory grains) : NeuronHostGrainBase(types, grains)
{
    protected override string GrainTypeName => NeuronTypeRegistry.AffineGrainType;
}
