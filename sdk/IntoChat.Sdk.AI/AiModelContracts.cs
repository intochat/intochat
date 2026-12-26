using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI;

public enum ModelRole
{
    Chat = 0,
    Fast = 1,
    Deep = 2,
    Vision = 3,
    Code = 4,
    Embed = 5,
    AudioIn = 6,
    AudioOut = 7,
}

[GenerateSerializer, Immutable, Alias("os.ai.model-catalog-snapshot")]
public sealed record ModelCatalogSnapshot(
    [property: Id(0)] ModelCard[] Models,
    [property: Id(1)] DateTimeOffset CapturedUtc);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IAiModels : INeuron
{
    public const string TypeName = "os.ai.models";
    public const string DefaultKey = "default";

    [ReadOnly]
    Task<ModelCatalogSnapshot> ListAsync(ModelRole? role = null, CancellationToken ct = default);

    [ReadOnly]
    Task<ModelCard?> ResolveRoleAsync(ModelRole role, CancellationToken ct = default);
}
