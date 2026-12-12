using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI.Connections;

[GenerateSerializer, Alias("ai.node-kind")]
[JsonConverter(typeof(JsonStringEnumConverter<InferenceNodeKind>))]
public enum InferenceNodeKind
{
    CloudProvider = 0,
    LocalServer = 1,
    RemoteCluster = 2,
}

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
    [property: Id(0)] string Id,
    [property: Id(1)] string Name,
    [property: Id(2)] Abilities Can,
    [property: Id(3)] Tier Tier = Tier.Balanced,
    [property: Id(4)] int? ContextWindowTokens = null);

[GenerateSerializer, Alias("ai.inference-node-config")]
public sealed record InferenceNodeConfig(
    [property: Id(0)] string Endpoint,
    [property: Id(1)] string? Title = null,
    [property: Id(2)] InferenceNodeKind Kind = InferenceNodeKind.RemoteCluster,
    [property: Id(3)] NodeCapabilities Capabilities = NodeCapabilities.Chat | NodeCapabilities.Embeddings);

[GenerateSerializer, Alias("ai.inference-node-view")]
public sealed record InferenceNodeView(
    [property: Id(0)] string ConnectionId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Endpoint,
    [property: Id(3)] InferenceNodeKind Kind,
    [property: Id(4)] ConnectionStatus Status,
    [property: Id(5)] NodeCapabilities Capabilities,
    [property: Id(6)] DiscoveredNodeModel[] Models,
    [property: Id(7)] string? Detail,
    [property: Id(8)] DateTimeOffset? ProbedAt);

[Signal("ai.inference-node.changed")]
public sealed record InferenceNodeChanged(InferenceNodeView Node) : Signal;

// A brain-scoped inference node connection ({brain}/connection/ai-node/{name}) for NVIDIA DGX Spark (vLLM / NIM / Riva),
// custom LAN/Tailscale OpenAI-compatible servers, or custom Ollama endpoints. Plain endpoint & discovered models live in state;
// optional Bearer credentials stay sealed inside ConnectionNeuron's vault.
[NeuronAlias(ConnectorId), DefaultNeuronType(ConnectorId)]
public interface IInferenceConnection : IConnection
{
    const string ConnectorId = "ai-node";
    const string ModelPrefix = "node:";

    static string KeyOf(string name) => $"connection/{ConnectorId}/{name}";

    static NeuronId NeuronIdOf(BrainId brain, string name) => new(brain, ConnectorId, KeyOf(name));

    static ModelId ModelIdOf(string connectionId, string rawModelId)
        => new($"{ModelPrefix}{connectionId}/{rawModelId}");

    static bool TryParseModelId(string? raw, out string connectionId, out string modelId)
    {
        connectionId = string.Empty;
        modelId = string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || !raw.StartsWith(ModelPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = raw.AsSpan(ModelPrefix.Length);
        var slash = rest.IndexOf('/');
        if (slash < 1 || slash >= rest.Length - 1)
        {
            return false;
        }

        connectionId = rest[..slash].Trim().ToString();
        modelId = rest[(slash + 1)..].Trim().ToString();
        return connectionId.Length is > 0 and <= 64 && modelId.Length is > 0 and <= 200;
    }

    [CallTimeout(30_000)]
    Task<InferenceNodeView> ConfigureNode(InferenceNodeConfig config, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<InferenceNodeView> ReadNode(CancellationToken ct = default);

    [CallTimeout(120_000)]
    Task<InferenceChatReply> CompleteChat(InferenceChatRequest request, CancellationToken ct = default);

    [CallTimeout(120_000)]
    IAsyncEnumerable<InferenceChatStreamUpdate> StreamChat(InferenceChatRequest request, CancellationToken ct = default);

    [CallTimeout(60_000)]
    Task<float[][]> GenerateEmbeddings(string modelId, string[] inputs, CancellationToken ct = default);

    [CallTimeout(60_000)]
    Task<string> TranscribeAudio(string modelId, byte[] wavBytes, string? language = null, CancellationToken ct = default);

    [CallTimeout(60_000)]
    Task<byte[]> SynthesizeSpeech(string modelId, string text, string? voice = null, CancellationToken ct = default);
}

[GenerateSerializer, Alias("ai.inference-node-chat-msg")]
public sealed record InferenceChatTurnMessage(
    [property: Id(0)] string Role,
    [property: Id(1)] string Text,
    [property: Id(2)] string? CallId = null,
    [property: Id(3)] string? ToolName = null,
    [property: Id(4)] string? ArgumentsJson = null);

[GenerateSerializer, Alias("ai.inference-node-tool-def")]
public sealed record InferenceChatToolSpec(
    [property: Id(0)] string Name,
    [property: Id(1)] string Description,
    [property: Id(2)] string ParametersJson);

[GenerateSerializer, Alias("ai.inference-node-chat-req")]
public sealed record InferenceChatRequest(
    [property: Id(0)] string ModelId,
    [property: Id(1)] InferenceChatTurnMessage[] Messages,
    [property: Id(2)] InferenceChatToolSpec[]? Tools = null,
    [property: Id(3)] int? MaxOutputTokens = null,
    [property: Id(4)] float? Temperature = null);

[GenerateSerializer, Alias("ai.inference-node-tool-call")]
public sealed record InferenceChatToolCall(
    [property: Id(0)] string CallId,
    [property: Id(1)] string Name,
    [property: Id(2)] string ArgumentsJson);

[GenerateSerializer, Alias("ai.inference-node-chat-reply")]
public sealed record InferenceChatReply(
    [property: Id(0)] string Text,
    [property: Id(1)] InferenceChatToolCall[] ToolCalls,
    [property: Id(2)] long? InputTokens = null,
    [property: Id(3)] long? OutputTokens = null);

[GenerateSerializer, Alias("ai.inference-node-chat-delta")]
public sealed record InferenceChatStreamUpdate(
    [property: Id(0)] string? TextDelta = null,
    [property: Id(1)] InferenceChatToolCall[]? ToolCalls = null,
    [property: Id(2)] long? InputTokens = null,
    [property: Id(3)] long? OutputTokens = null);
