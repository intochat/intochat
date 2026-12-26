using Orleans;
using Orleans.Concurrency;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Contracts;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.AI.Connections;

[GenerateSerializer, Alias("ai.node-kind")]
[JsonConverter(typeof(JsonStringEnumConverter<InferenceNodeKind>))]
public enum InferenceNodeKind { CloudProvider = 0, LocalServer = 1, RemoteCluster = 2 }

[Flags]
[GenerateSerializer, Alias("ai.node-capabilities")]
[JsonConverter(typeof(JsonStringEnumConverter<NodeCapabilities>))]
public enum NodeCapabilities
{
    None = 0,
    Chat = 1 << 0,
    Embeddings = 1 << 1,
    Stt = 1 << 2,
    Tts = 1 << 3,
    Realtime = 1 << 4,
    FineTuning = 1 << 5,
}

[GenerateSerializer, Alias("ai.inference-node-model")]
public sealed record DiscoveredNodeModel(
    [property: Id(0)] string Id, [property: Id(1)] string Name, [property: Id(2)] Abilities Can,
    [property: Id(3)] Tier Tier = Tier.Balanced, [property: Id(4)] int? ContextWindowTokens = null);

[GenerateSerializer, Alias("ai.inference-node-config")]
public sealed record InferenceNodeConfig(
    [property: Id(0)] string Endpoint, [property: Id(1)] string? Title = null,
    [property: Id(2)] InferenceNodeKind Kind = InferenceNodeKind.RemoteCluster,
    [property: Id(3)] NodeCapabilities Capabilities = NodeCapabilities.Chat | NodeCapabilities.Embeddings);

[GenerateSerializer, Alias("ai.inference-node-view")]
public sealed record InferenceNodeView(
    [property: Id(0)] string ConnectionId, [property: Id(1)] string Title, [property: Id(2)] string Endpoint,
    [property: Id(3)] InferenceNodeKind Kind, [property: Id(4)] ConnectionStatus Status,
    [property: Id(5)] NodeCapabilities Capabilities, [property: Id(6)] DiscoveredNodeModel[] Models,
    [property: Id(7)] string? Detail, [property: Id(8)] DateTimeOffset? ProbedAt);

[Signal("ai.inference-node.changed")]
public sealed record InferenceNodeChanged(InferenceNodeView Node) : Signal;

[NeuronAlias(ConnectorId), DefaultNeuronType(ConnectorId)]
public interface IInferenceConnection : IConnection
{
    const string ConnectorId = "ai-node";
    const string ModelPrefix = "node:";

    static string KeyOf(string name) => $"connection/{ConnectorId}/{name}";
    static NeuronId NeuronIdOf(BrainId brain, string name) => new(brain, ConnectorId, KeyOf(name));
    static ModelId ModelIdOf(string connectionId, string rawModelId) => new($"{ModelPrefix}{connectionId}/{rawModelId}");

    static bool TryParseModelId(string? raw, out string connectionId, out string modelId)
    {
        connectionId = string.Empty;
        modelId = string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || !raw.StartsWith(ModelPrefix, StringComparison.OrdinalIgnoreCase)) { return false; }
        var rest = raw.AsSpan(ModelPrefix.Length);
        var slash = rest.IndexOf('/');
        if (slash < 1 || slash >= rest.Length - 1) { return false; }
        connectionId = rest[..slash].Trim().ToString();
        modelId = rest[(slash + 1)..].Trim().ToString();
        return connectionId.Length is > 0 and <= 64 && modelId.Length is > 0 and <= 200;
    }

    [ResponseTimeout("00:00:30")] Task<InferenceNodeView> ConfigureNode(InferenceNodeConfig config, CancellationToken ct = default);
    [ReadOnly, AlwaysInterleave] Task<InferenceNodeView> ReadNode(CancellationToken ct = default);
    [ReadOnly, AlwaysInterleave] Task<ResolvedInferenceEndpoint> ResolveEndpoint(CancellationToken ct = default);
}

[GenerateSerializer, Alias("ai.resolved-inference-endpoint")]
public sealed record ResolvedInferenceEndpoint(
    [property: Id(0)] string BaseV1Url,
    [property: Id(1)] string? BearerToken = null);
