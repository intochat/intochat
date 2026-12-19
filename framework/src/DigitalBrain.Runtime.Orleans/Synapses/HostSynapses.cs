using DigitalBrain.Units;
using DigitalBrain.Runtime.Orleans.Hosting;
using Orleans;

using OrleansSdk = Orleans;
namespace DigitalBrain.Runtime.Orleans.Synapses;

[Alias("neuron.synapse-host")]
internal interface ISynapseHost : IGrainWithStringKey
{
    [OrleansSdk.Concurrency.AlwaysInterleave, Alias("admit")]
    Task Admit(NeuronId subscriber, string[] signalAliases);

    [OrleansSdk.Concurrency.OneWay, Alias("nudge")]
    Task Nudge(long upTo);

    [OrleansSdk.Concurrency.OneWay, Alias("offer")]
    Task Offer(NeuronId publisher, JournaledSignalPayload payload, DateTimeOffset at);

    [OrleansSdk.Concurrency.OneWay, Alias("catch-up")]
    Task CatchUp();

    [Alias("ensure-brain-wide")]
    Task EnsureBrainWide(string[] signalAliases);

    [Alias("remove-brain-wide")]
    Task RemoveBrainWide();
}
