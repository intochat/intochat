using IntoChat.Contracts;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI.Agents;

[Signal("ai.agent-directory.changed")]
[GenerateSerializer, Immutable, Alias("ai.agent-directory.changed")]
public sealed record AgentDirectoryChanged(
    [property: Id(0)] string BrainId,
    [property: Id(1)] string Handle,
    [property: Id(2)] string PreviousDisplayName,
    [property: Id(3)] string CurrentDisplayName,
    [property: Id(4)] string Action) : Signal;

[NeuronAlias("ai.agent-directory"), DefaultNeuronType("ai.agent-directory"), DefaultNeuronKey("default")]
public interface IAgentDirectory : IGrainWithStringKey
{
    public const string TypeName = "ai.agent-directory";
    public const string DefaultKey = "default";
    public const string PrimaryAgentHandle = "default";

    [ReadOnly]
    Task<AgentDefinition> GetPrimaryAsync(CancellationToken ct = default);

    [ReadOnly]
    Task<AgentDefinition?> GetAsync(string handle, CancellationToken ct = default);

    [ReadOnly]
    Task<AgentDefinition[]> ListAsync(CancellationToken ct = default);

    Task<AgentDefinition> UpsertAsync(AgentDefinition definition, CancellationToken ct = default);

    Task<AgentDefinition> RenamePrimaryAsync(
        string displayName,
        string? tone = null,
        string? instructions = null,
        CancellationToken ct = default);

    Task<bool> DeleteAsync(string handle, CancellationToken ct = default);
}
