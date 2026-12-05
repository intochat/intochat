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

[DigitalBrain.Contracts.NeuronAlias("ai.memory-ingestor"), DigitalBrain.Contracts.DefaultNeuronType("ai.memory-ingestor"), DigitalBrain.Contracts.DefaultNeuronKey(DefaultKey)]
public interface IMemoryIngestor
{
    const string DefaultKey = "default";

    Task<MemoryIngestReport> ImportSqliteExports(string? calendarPath, string? plaudPath);
}
