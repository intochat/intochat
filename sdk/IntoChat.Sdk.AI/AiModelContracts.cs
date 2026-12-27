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

[GenerateSerializer, Immutable, Alias("ai.model-descriptor")]
public sealed record ModelDescriptorDto(
    [property: Id(0)] string ModelId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string Subtitle,
    [property: Id(3)] bool IsLocal = false);

[GenerateSerializer, Immutable, Alias("ai.provider-status")]
public sealed record ModelProviderStatusDto(
    [property: Id(0)] string ProviderId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string BrandAsset,
    [property: Id(3)] bool IsConfigured,
    [property: Id(4)] bool IsLocal,
    [property: Id(5)] ModelDescriptorDto[] Models);

[GenerateSerializer, Immutable, Alias("ai.provider-router-snapshot")]
public sealed record ProviderRouterSnapshotDto(
    [property: Id(0)] string SelectedModelId,
    [property: Id(1)] ModelProviderStatusDto[] Providers);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IAiModels : INeuron
{
    public const string TypeName = "os.ai.models";
    public const string DefaultKey = "default";

    [ReadOnly]
    Task<ModelCatalogSnapshot> ListAsync(ModelRole? role = null, CancellationToken ct = default);

    [ReadOnly]
    Task<ModelCard?> ResolveRoleAsync(ModelRole role, CancellationToken ct = default);

    [ReadOnly]
    Task<ProviderRouterSnapshotDto> ReadRouterAsync(CancellationToken ct = default);

    Task<ProviderRouterSnapshotDto> SelectRouterModelAsync(string modelId, CancellationToken ct = default);

    Task SetProviderConfiguredAsync(string providerId, bool configured, CancellationToken ct = default);
}
