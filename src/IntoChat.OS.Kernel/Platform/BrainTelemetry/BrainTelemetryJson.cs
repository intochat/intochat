using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

internal sealed record LobeInspectionDto(string LobeId, string Label, int ChildCount);

internal sealed record BehaviorInspectionDto(
    string ScriptId,
    string? Status,
    string? Sha256,
    long? ProcessedCount,
    string? LastError,
    IReadOnlyList<string>? ScopedContracts,
    IReadOnlyList<string>? SubscribedSignals);

internal sealed record MemoryNoteInspectionDto(
    string Id,
    string Kind,
    string Scope,
    string Trust,
    string Subject,
    string Body,
    int Importance,
    string RecordedAt);

internal sealed record MemoryFactInspectionDto(
    string Id,
    string Subject,
    string Text,
    int Importance,
    string RecordedAt);

internal sealed record MemoryEpisodeInspectionDto(
    string Id,
    string Agent,
    string Summary,
    int Importance,
    string RecordedAt);

internal sealed record RelateNodeInspectionDto(
    string ElementId,
    IReadOnlyList<string> Labels,
    JsonObject Properties);

internal sealed record TraceSignalInspectionDto(
    long Sequence,
    string Publisher,
    string Alias,
    string At);

internal sealed record ResonanceNodeInspectionDto(
    string NodeId,
    string Kind,
    int HierarchyLevel,
    float Activation,
    double System1OffloadPercent,
    double FractalDimension,
    int PromotedRuleCount,
    string? RuleId,
    float? VerificationScore,
    string? CompiledSha256);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LobeInspectionDto))]
[JsonSerializable(typeof(BehaviorInspectionDto))]
[JsonSerializable(typeof(MemoryNoteInspectionDto))]
[JsonSerializable(typeof(MemoryFactInspectionDto))]
[JsonSerializable(typeof(MemoryEpisodeInspectionDto))]
[JsonSerializable(typeof(RelateNodeInspectionDto))]
[JsonSerializable(typeof(TraceSignalInspectionDto[]))]
[JsonSerializable(typeof(ResonanceNodeInspectionDto))]
internal sealed partial class BrainTelemetryJsonContext : JsonSerializerContext
{
    public static JsonObject ToJsonObject(IReadOnlyDictionary<string, object?> properties)
    {
        var obj = new JsonObject();
        foreach (var (key, value) in properties)
        {
            obj[key] = value switch
            {
                null => null,
                string s => JsonValue.Create(s),
                bool b => JsonValue.Create(b),
                int i => JsonValue.Create(i),
                long l => JsonValue.Create(l),
                double d => JsonValue.Create(d),
                float f => JsonValue.Create(f),
                decimal m => JsonValue.Create(m),
                _ => JsonValue.Create(value.ToString()),
            };
        }

        return obj;
    }
}
