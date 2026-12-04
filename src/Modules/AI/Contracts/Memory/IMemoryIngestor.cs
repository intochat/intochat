namespace IntoChat.OS.Modules.AI.Memory;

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

[DigitalBrain.Contracts.NeuronAlias("ai.memory-ingestor"), DigitalBrain.Contracts.DefaultNeuronType("ai.memory-ingestor")]
public interface IMemoryIngestor
{
    Task<MemoryIngestReport> ImportSqliteExports(string? calendarPath, string? plaudPath);
}
