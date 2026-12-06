using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.AI.Memory;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExportKind
{
    CalendarSqlite,
    PlaudSqlite,
}

public sealed record ImportSource(ExportKind Kind, string ArtifactId);

public sealed record IngestJobStatus(
    string JobId,
    string BrainId,
    string State,
    MemoryIngestReport? Report = null,
    string? Error = null,
    DateTimeOffset? StartedAtUtc = null,
    DateTimeOffset? CompletedAtUtc = null);

public interface IImportArtifactStore
{
    Task<string> SaveAsync(string brainId, string fileName, Stream content, CancellationToken ct = default);
    Task<string?> ResolvePathAsync(string brainId, string artifactIdOrPath, ExportKind kind, CancellationToken ct = default);
}

public sealed record MemoryIngestReport(
    string BrainId,
    int MeetingsProcessed,
    int RecordingsProcessed,
    int MatchedRecordings,
    int SummaryVectorsUpserted,
    int TranscriptChunksUpserted,
    int ActionItemsExtracted,
    int GraphBatchesExecuted,
    int TasksUpserted);

[DigitalBrain.Contracts.NeuronAlias("ai.memory-ingestor"), DigitalBrain.Contracts.DefaultNeuronType("ai.memory-ingestor"), DigitalBrain.Contracts.DefaultNeuronKey(DefaultKey)]
public interface IMemoryIngestor
{
    const string DefaultKey = "default";

    Task<MemoryIngestReport> ImportSqliteExports(string? calendarPath, string? plaudPath);

    Task<IngestJobStatus> StartImport(ImportSource[] sources);

    Task<IngestJobStatus?> GetImportStatus(string jobId);
}
