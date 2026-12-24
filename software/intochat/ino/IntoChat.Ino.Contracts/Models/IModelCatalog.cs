using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.AI.Models;

[NeuronAlias("ai.models"), DefaultNeuronType("ai.models")]
[Public]
public interface IModelCatalog
{
    const string SystemBrain = "system";
    static string Key(string brainId) => $"{brainId}/main";
    static string DeploymentKey => Key(SystemBrain);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<ModelCard[]> List(Abilities need = Abilities.None);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<ModelId> Pick(ModelRole role, ModelId? turn = null);
    Task SetRole(ModelRole role, ModelId model);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<RoleMap> Roles();
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<ModelAvailability[]> Availability();
    Task SaveProviderCredential(string provider, string credentialValue);
}

public sealed record ModelAvailability(ModelId Model, bool Ready, string? Reason);
