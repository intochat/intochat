using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Models;

[NeuronAlias("ai.models"), DefaultNeuronType("ai.models")]
[Public]
public interface IModelCatalog
{
    const string SystemBrain = "system";
    static string Key(string brainId) => $"{brainId}/main";
    static string DeploymentKey => Key(SystemBrain);

    [ReadOnlyCall, Interleaves] Task<ModelCard[]> List(Abilities need = Abilities.None);
    [ReadOnlyCall, Interleaves] Task<ModelId> Pick(ModelRole role, ModelId? turn = null);
    Task SetRole(ModelRole role, ModelId model);
    [ReadOnlyCall, Interleaves] Task<RoleMap> Roles();
    [ReadOnlyCall, Interleaves] Task<ModelAvailability[]> Availability();
    Task SaveProviderCredential(string provider, string credentialValue);
}

public sealed record ModelAvailability(ModelId Model, bool Ready, string? Reason);
