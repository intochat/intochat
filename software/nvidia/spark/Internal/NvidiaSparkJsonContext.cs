using System.Text.Json.Serialization;

namespace Nvidia.Software.Spark.Internal;

/// <summary>
/// One node's memory. The swapped totals count since the node booted; pressure is the kernel's ten second average, in percent.
/// The age is given for the worker, whose last figures stay for as long as it does not answer.
/// </summary>
internal sealed record SparkNodeMemoryWire(
    double TotalGib,
    double UsedGib,
    double FreeGib,
    double SwapUsedGib,
    double? SwappedInMib = null,
    double? SwappedOutMib = null,
    double? SwapInMibPerSec = null,
    double? SwapOutMibPerSec = null,
    double? PressureSomeAvg10 = null,
    double? PressureFullAvg10 = null,
    double? AgeSec = null);

/// <summary>
/// What the chat engine says about itself on its loopback metrics page. A count the page does not carry is left out:
/// an engine without speculative decoding has no drafts, which is not the same as zero drafts.
/// </summary>
internal sealed record SparkEngineWire(
    long? Drafts = null,
    long? DraftTokens = null,
    long? AcceptedTokens = null,
    long? VerifiedTokens = null,
    int? RequestsRunning = null,
    int? RequestsWaiting = null,
    double? KvCacheUse = null,
    string? Version = null,
    string? ImageDigest = null,
    string? WorkerImageDigest = null);

internal sealed record SparkBackendsStatusWire(
    [property: JsonPropertyName("deepseek-v4-flash")] bool DeepSeekV4Flash,
    [property: JsonPropertyName("muse-glimmer-1.5-uncensored")] bool MuseGlimmerUncensored,
    [property: JsonPropertyName("personaplex-7b")] bool PersonaPlex7b,
    [property: JsonPropertyName("flux-schnell")] bool FluxSchnell);

/// <summary>What a backend does now.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SparkBackendState>))]
internal enum SparkBackendState
{
    /// <summary>On its way up. Also each backend's state until the gateway has looked at it for the first time.</summary>
    [JsonStringEnumMemberName("starting")]
    Starting,

    [JsonStringEnumMemberName("loaded")]
    Loaded,

    /// <summary>Not in memory, and the files that a request needs to start it are there.</summary>
    [JsonStringEnumMemberName("on_demand")]
    OnDemand,

    [JsonStringEnumMemberName("down")]
    Down,

    /// <summary>The machine where it would run does not have its files.</summary>
    [JsonStringEnumMemberName("not_configured")]
    NotConfigured,
}

internal sealed record SparkBackendStatesWire(
    [property: JsonPropertyName("deepseek-v4-flash")] SparkBackendState DeepSeekV4Flash,
    [property: JsonPropertyName("muse-glimmer-1.5-uncensored")] SparkBackendState MuseGlimmerUncensored,
    [property: JsonPropertyName("personaplex-7b")] SparkBackendState PersonaPlex7b,
    [property: JsonPropertyName("flux-schnell")] SparkBackendState FluxSchnell);

/// <summary>
/// <see cref="Backends"/> says what can take a request, <see cref="States"/> what each backend does. <see cref="AgeSec"/> is the
/// time since the gateway began to read the chat engine and the head node's memory; it is missing until it has read both.
/// </summary>
internal sealed record SparkClusterHealthWire(
    string Status,
    string Summary,
    SparkNodeMemoryWire Pgx1,
    SparkNodeMemoryWire? Pgx2,
    double SwapUsedGib,
    SparkBackendsStatusWire Backends,
    string? VoiceWsUrl,
    SparkEngineWire? Engine = null,
    SparkBackendStatesWire? States = null,
    double? AgeSec = null);

/// <summary>The context length is what the running engine reports, in tokens. It is missing while the engine does not run.</summary>
internal sealed record SparkBackendWire(SparkBackendState State, int? ContextLength = null);

internal sealed record SparkBackendsWire(
    [property: JsonPropertyName("deepseek-v4-flash")] SparkBackendWire DeepSeekV4Flash,
    [property: JsonPropertyName("muse-glimmer-1.5-uncensored")] SparkBackendWire MuseGlimmerUncensored,
    [property: JsonPropertyName("personaplex-7b")] SparkBackendWire PersonaPlex7b,
    [property: JsonPropertyName("flux-schnell")] SparkBackendWire FluxSchnell);

internal sealed record SparkClusterStatusWire(
    string ClusterName,
    string? ClusterId,
    string? GatewayVersion,
    string? GatewayUrl,
    string? VoiceWsUrl,
    string Status,
    string Summary,
    SparkBackendsWire Backends,
    SparkNodeMemoryWire? HeadMemory,
    SparkNodeMemoryWire? WorkerMemory,
    SparkEngineWire? Engine,
    double? AgeSec);

internal sealed record SparkEngineVersionWire(string? Version);

/// <summary>The parts that the gateway reads of vLLM's model list and of llama.cpp's properties page.</summary>
internal sealed record SparkEngineModelsWire(SparkEngineModelWire[]? Data);
internal sealed record SparkEngineModelWire(string? Id, int? MaxModelLen);
internal sealed record SparkLlamaPropsWire(SparkLlamaGenerationWire? DefaultGenerationSettings);
internal sealed record SparkLlamaGenerationWire(int? NCtx);

internal sealed record SparkModelWire(
    string Id,
    string Object,
    long Created,
    string OwnedBy,
    string[] Capabilities,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VoiceWsUrl = null);

internal sealed record SparkModelsResponseWire(
    string Object,
    SparkModelWire[] Data,
    string? VoiceWsUrl);

internal sealed record SparkDiscoveryBeaconWire(
    string Service,
    string? GatewayUrl,
    string? VoiceWsUrl,
    string Summary,
    SparkBackendsStatusWire Backends,
    string Status,
    string ClusterName,
    string? ClusterId);

internal sealed record SparkImageDataWire(
    [property: JsonPropertyName("b64_json")] string B64Json);

internal sealed record SparkImageResponseWire(
    long Created,
    SparkImageDataWire[] Data);

internal sealed record SparkMetricEntryWire(
    double Ts,
    string Endpoint,
    string RequestedModel,
    string Model,
    bool Stream,
    int Status,
    double WallMs,
    double? TtftMs,
    int PromptTokens,
    int CompletionTokens,
    int TotalTokens,
    double? TokPerSec,
    int ToolCallsCount,
    string[] ToolNames);

internal sealed record SparkModelMetricAggregateWire(
    int Requests,
    int Errors,
    int PromptTokens,
    int CompletionTokens,
    int TotalTokens,
    int ToolCalls,
    double? MeanTokPerSec,
    double? MeanTtftMs);

internal sealed record SparkMetricsResponseWire(
    int Count,
    int TotalPromptTokens,
    int TotalCompletionTokens,
    int TotalTokens,
    int TotalToolCalls,
    Dictionary<string, SparkModelMetricAggregateWire> ByModel,
    SparkMetricEntryWire[] Entries);

internal sealed record SparkResetResponseWire(bool Reset, int Count);

internal sealed record SparkChatMsgWire(string Role, string? Content);
internal sealed record SparkChatReqWire(string Model, SparkChatMsgWire[] Messages, bool? Stream, float? Temperature, int? MaxTokens);
internal sealed record SparkChatChoiceMsgWire(string? Content);
internal sealed record SparkChatChoiceWire(SparkChatChoiceMsgWire? Message);
internal sealed record SparkChatRespWire(SparkChatChoiceWire[]? Choices);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SparkClusterHealthWire))]
[JsonSerializable(typeof(SparkClusterStatusWire))]
[JsonSerializable(typeof(SparkEngineVersionWire))]
[JsonSerializable(typeof(SparkEngineModelsWire))]
[JsonSerializable(typeof(SparkLlamaPropsWire))]
[JsonSerializable(typeof(SparkModelsResponseWire))]
[JsonSerializable(typeof(SparkDiscoveryBeaconWire))]
[JsonSerializable(typeof(SparkImageResponseWire))]
[JsonSerializable(typeof(SparkMetricsResponseWire))]
[JsonSerializable(typeof(SparkResetResponseWire))]
[JsonSerializable(typeof(SparkChatReqWire))]
[JsonSerializable(typeof(SparkChatRespWire))]
internal sealed partial class NvidiaSparkJsonContext : JsonSerializerContext;
