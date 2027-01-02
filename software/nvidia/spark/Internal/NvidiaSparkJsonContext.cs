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

internal sealed record SparkClusterHealthWire(
    string Status,
    string Summary,
    SparkNodeMemoryWire Pgx1,
    SparkNodeMemoryWire? Pgx2,
    double SwapUsedGib,
    SparkBackendsStatusWire Backends,
    string? VoiceWsUrl,
    SparkEngineWire? Engine = null);

internal sealed record SparkEngineVersionWire(string? Version);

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
    string GatewayUrl,
    string VoiceWsUrl,
    string Summary,
    SparkBackendsStatusWire Backends,
    string Status);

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
[JsonSerializable(typeof(SparkEngineVersionWire))]
[JsonSerializable(typeof(SparkModelsResponseWire))]
[JsonSerializable(typeof(SparkDiscoveryBeaconWire))]
[JsonSerializable(typeof(SparkImageResponseWire))]
[JsonSerializable(typeof(SparkMetricsResponseWire))]
[JsonSerializable(typeof(SparkResetResponseWire))]
[JsonSerializable(typeof(SparkChatReqWire))]
[JsonSerializable(typeof(SparkChatRespWire))]
internal sealed partial class NvidiaSparkJsonContext : JsonSerializerContext;
