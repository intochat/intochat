using DigitalBrain.Runtime.Orleans.Serialization;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Topology;

[Alias("DigitalBrain.Runtime.Orleans.Topology.IBrainFieldGrain")]
public interface IBrainFieldGrain : IGrainWithStringKey
{
    [Alias("UpsertSynapseAsync")]
    Task UpsertSynapseAsync(OrleansUtf8Payload synapsePayload);

    [Alias("DeleteSynapseAsync")]
    Task<bool> DeleteSynapseAsync(string synapseId);

    [Alias("DeletePackSynapsesAsync")]
    Task<int> DeletePackSynapsesAsync(string packId);

    [Alias("LoadSynapsesAsync")]
    Task<OrleansUtf8Payload> LoadSynapsesAsync();

    [Alias("ReinforceSynapseAsync")]
    Task<bool> ReinforceSynapseAsync(string synapseId, float deltaStep, float rowExcitatoryBudget);
}
