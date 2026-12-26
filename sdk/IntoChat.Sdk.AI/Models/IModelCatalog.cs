using Orleans.Concurrency;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.AI.Models;

[NeuronAlias("ai.models"), DefaultNeuronType("ai.models")]
[Public]
public interface IModelCatalog
{
    const string SystemBrain = "system";
    static string Key(string brainId) => $"{brainId}/main";
    static string DeploymentKey => Key(SystemBrain);

    [ReadOnly, AlwaysInterleave] Task<ModelCard[]> List(Abilities need = Abilities.None);
    [ReadOnly, AlwaysInterleave] Task<ModelId> Pick(ModelRole role, ModelId? turn = null);
    Task SetRole(ModelRole role, ModelId model);
    [ReadOnly, AlwaysInterleave] Task<RoleMap> Roles();
    [ReadOnly, AlwaysInterleave] Task<ModelAvailability[]> Availability();
    Task SaveProviderCredential(string provider, string credentialValue);
}

public sealed record ModelAvailability(ModelId Model, bool Ready, string? Reason);
