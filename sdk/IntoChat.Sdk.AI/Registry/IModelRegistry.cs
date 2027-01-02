using IntoChat.Contracts;
using IntoChat.Sdk.AI.Devices;
using System.Text.Json.Serialization;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI;

[GenerateSerializer, Immutable, Alias("ai.model-descriptor")]
public sealed record ModelDescriptorDto(
    [property: Id(0)] string ModelId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string Subtitle,
    [property: Id(3)] bool IsLocal = false)
{
    [Id(4)] public string[]? Tags { get; init; }
    [Id(5)] public string[]? Capabilities { get; init; }

    public bool HasCapability(string capability)
        => Capabilities is { Length: > 0 }
        && Capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase);
}

[GenerateSerializer, Immutable, Alias("ai.provider-status")]
public sealed record ModelProviderStatusDto(
    [property: Id(0)] string ProviderId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string BrandAsset,
    [property: Id(3)] bool IsConfigured,
    [property: Id(4)] bool IsLocal,
    [property: Id(5)] ModelDescriptorDto[] Models)
{
    [Id(6)] public string? AuthMode { get; init; }
    [Id(7)] public string? StatusDetail { get; init; }
}

[GenerateSerializer, Immutable, Alias("ai.model-role-binding")]
public sealed record ModelRoleBindingDto(
    [property: Id(0)] ModelRole Role,
    [property: Id(1)] string ConfiguredModelId,
    [property: Id(2)] string ResolvedModelId,
    [property: Id(3)] string ResolvedDisplayName,
    [property: Id(4)] string EngineLabel,
    [property: Id(5)] bool IsReady);

[GenerateSerializer, Immutable, Alias("ai.local-runtime-status")]
public sealed record LocalRuntimeStatusDto(
    [property: Id(0)] string RuntimeId,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string EndpointOrPath,
    [property: Id(3)] bool IsAvailable,
    [property: Id(4)] ModelDescriptorDto[] Models);

[GenerateSerializer, Immutable, Alias("ai.provider-probe-result")]
public sealed record ProviderProbeResultDto(
    [property: Id(0)] bool Ok,
    [property: Id(1)] string Summary,
    [property: Id(2)] string? ResolvedModelId = null,
    [property: Id(3)] int LatencyMs = 0);

/// <summary>Whether the picked IntoChat cluster, or another private model server in its place, can answer a chat now.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ClusterState>))]
public enum ClusterState
{
    /// <summary>No cluster is picked.</summary>
    NotSetUp,
    Ready,

    /// <summary>The cluster answers, and its chat engine is on its way up.</summary>
    Starting,

    /// <summary>The cluster is silent, or its chat engine is down.</summary>
    CannotAnswer,
}

[GenerateSerializer, Immutable, Alias("ai.provider-router-snapshot")]
public sealed record ProviderRouterSnapshotDto(
    [property: Id(0)] string SelectedModelId,
    [property: Id(1)] ModelProviderStatusDto[] Providers,
    [property: Id(2)] string ActiveRouteSummary = "",
    [property: Id(3)] ModelRoleBindingDto[]? RoleBindings = null,
    [property: Id(4)] LocalRuntimeStatusDto[]? LocalRuntimes = null,
    [property: Id(5)] string RoutingProfile = "balanced")
{
    [Id(6)] public string? IntoChatEndpoint { get; init; }
    [Id(7)] public ModelModeDescriptorDto[]? AvailableModes { get; init; }
    [Id(8)] public string? ClusterSummary { get; init; }
    [Id(9)] public string? VoiceWsUrl { get; init; }

    /// <summary>The custom OpenAI server, from Settings or the configuration. Its models are listed and run there.</summary>
    [Id(10)] public string? OpenAiEndpoint { get; init; }

    /// <summary>From the same probe as <see cref="ClusterSummary"/>. Null when this kernel does not look for clusters.</summary>
    [Id(11)] public ClusterState? ClusterState { get; init; }
}

[GenerateSerializer, Immutable, Alias("ai.resolved-route")]
public sealed record ResolvedRoute(
    [property: Id(0)] ModelRole Role,
    [property: Id(1)] ModelId ModelId,
    [property: Id(2)] RuntimeId Runtime,
    [property: Id(3)] ModelAbilities Abilities,
    [property: Id(4)] int MaxContextTokens,
    [property: Id(5)] bool IsLocal,
    [property: Id(6)] string DisplayName);

[GenerateSerializer, Immutable, Alias("ai.model-registry-snapshot")]
public sealed record ModelRegistrySnapshot(
    [property: Id(0)] ModelCard[] Models,
    [property: Id(1)] RoutingProfile Profile,
    [property: Id(2)] ModelRoleBindingDto[] RoleBindings,
    [property: Id(3)] DateTimeOffset CapturedUtc,
    [property: Id(4)] ModelManifest[]? Manifests = null);

[NeuronAlias(TypeName, Formerly = ["os.ai.models", "ai.models"]), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IModelRegistry : INeuron
{
    public const string TypeName = "os.ai.registry";
    public const string DefaultKey = "default";

    [ReadOnly]
    Task<ModelRegistrySnapshot> ReadAsync(CancellationToken ct = default);

    [ReadOnly]
    Task<ModelManifest[]> ListManifestsAsync(CancellationToken ct = default);

    Task RegisterManifestAsync(ModelManifest manifest, CancellationToken ct = default);

    [ReadOnly]
    Task<ResolvedRoute> ResolveAsync(
        ModelRole role,
        ModelAbilities required,
        int minContextTokens = 16_384,
        CancellationToken ct = default);

    Task<ProviderRouterSnapshotDto> BindRoleAsync(ModelRole role, ModelId? modelId, CancellationToken ct = default);

    Task<ProviderRouterSnapshotDto> SetProfileAsync(RoutingProfile profile, CancellationToken ct = default);

    [ReadOnly]
    Task<ProviderRouterSnapshotDto> ReadRouterAsync(CancellationToken ct = default);

    Task<ProviderRouterSnapshotDto> SelectRouterModelAsync(string modelId, CancellationToken ct = default);

    Task<ProviderProbeResultDto> ProbeAsync(string? providerId = null, CancellationToken ct = default);

    Task SetProviderConfiguredAsync(string providerId, bool configured, CancellationToken ct = default);

    Task<ProviderRouterSnapshotDto> SetIntoChatEndpointAsync(string? endpointUrl, CancellationToken ct = default);

    Task<ProviderRouterSnapshotDto> SetOpenAiEndpointAsync(string? endpointUrl, CancellationToken ct = default);
}
