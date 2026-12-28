using IntoChat.Contracts;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI.Capabilities;

public static class CapabilityKind
{
    public const string Software = "software";
    public const string Neuron = "neuron";
    public const string Tool = "tool";
    public const string Mcp = "mcp";
    public const string Agent = "agent";
}

[GenerateSerializer, Alias("ai.capability.descriptor")]
public sealed record CapabilityDescriptor(
    [property: Id(0)] string Id,
    [property: Id(1)] string Kind,
    [property: Id(2)] string DisplayName,
    [property: Id(3)] string Description,
    [property: Id(4)] string[] Capabilities,
    [property: Id(5)] string[] RoutingExamples,
    [property: Id(6)] string? ContractName = null,
    [property: Id(7)] string? SoftwareId = null);

[GenerateSerializer, Alias("ai.capability.hit")]
public sealed record CapabilityHit(
    [property: Id(0)] CapabilityDescriptor Capability,
    [property: Id(1)] float Score);

[NeuronAlias("ai.capability-index"), DefaultNeuronType("ai.capability-index"), DefaultNeuronKey("default")]
public interface ICapabilityIndex : IGrainWithStringKey
{
    public const string TypeName = "ai.capability-index";
    public const string DefaultKey = "default";

    Task<CapabilityHit[]> HybridSearchAsync(
        string query,
        float[]? queryEmbedding = null,
        int top = 8,
        float minScore = 0.35f,
        CancellationToken ct = default);

    [ReadOnly]
    Task<CapabilityDescriptor[]> ListAllAsync(CancellationToken ct = default);
}
