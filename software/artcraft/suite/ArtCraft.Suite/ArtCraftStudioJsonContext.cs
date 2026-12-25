using System.Text.Json.Serialization;

namespace ArtCraft.Suite;

public sealed record ArtCraftStudioCommandRecord(
    string Tool,
    string ParamsJson,
    string Summary,
    DateTimeOffset ExecutedAtUtc);

public sealed record ArtCraftStudioStateDocument(
    string BrainId,
    string StudioId,
    string WorkspacePath,
    int Revision,
    DateTimeOffset UpdatedAtUtc,
    Dictionary<string, string> Cells,
    Dictionary<string, string> ComputedValues,
    List<string> Layers,
    Dictionary<string, string> Metadata,
    List<ArtCraftStudioCommandRecord> History);

public sealed record ArtCraftToolExecutionResult(
    bool Ok,
    string StudioId,
    string Tool,
    string WorkspacePath,
    int Revision,
    string Summary,
    string? OutputPath,
    Dictionary<string, string>? Data,
    DateTimeOffset ExecutedAtUtc);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = false,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ArtCraftStudioStateDocument))]
[JsonSerializable(typeof(ArtCraftToolExecutionResult))]
[JsonSerializable(typeof(ArtCraftStudioCommandRecord))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(List<string>))]
public sealed partial class ArtCraftStudioJsonContext : JsonSerializerContext;
