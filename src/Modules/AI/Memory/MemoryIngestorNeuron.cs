using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.Sqlite;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Kernel-side personal memory ingestor neuron. Runs inside the active brain (<see cref="Neuron.Id"/>)
/// so <see cref="IVectorMemoryIndex"/>, <see cref="IRelateGraph"/>, <see cref="IAgentContext"/>
/// (<c>context/personal.standing</c>), and <see cref="ITasks"/> are all live and brain-scoped.
/// </summary>
[Neuron("ai.memory-ingestor")]
internal sealed class MemoryIngestorNeuron(IVectorMemoryIndex vectorIndex) : Neuron, IMemoryIngestor
{
    public async Task<MemoryIngestReport> ImportSqliteExports(string? calendarPath, string? plaudPath)
    {
        var brainId = Id.Brain.Value;
        var graph = Brain.Get<IRelateGraph>();
        var standingContext = Brain.Get<IAgentContext>("context/personal.standing");
        var tasks = Brain.Get<ITasks>();

        var importer = new PersonalExportsImporter(vectorIndex);
        var calendarSqlite = TryResolveSqliteNeuron(calendarPath);
        var plaudSqlite = TryResolveSqliteNeuron(plaudPath);

        var report = calendarSqlite is not null || plaudSqlite is not null
            ? await importer.ImportFromSqliteNeuronsAsync(
                brainId,
                calendarSqlite,
                plaudSqlite,
                graph,
                standingContext,
                tasks)
            : await importer.ImportSqliteAsync(
                brainId,
                calendarPath,
                plaudPath,
                graph,
                standingContext,
                tasks);

        return new MemoryIngestReport(
            BrainId: brainId,
            MeetingsProcessed: report.MeetingsProcessed,
            RecordingsProcessed: report.RecordingsProcessed,
            MatchedRecordings: report.MatchedRecordings,
            SummaryVectorsUpserted: report.SummaryVectorsUpserted,
            TranscriptChunksUpserted: report.TranscriptChunksUpserted,
            ActionItemsExtracted: report.ActionItems.Length,
            GraphBatchesExecuted: report.GraphBatchesExecuted,
            TasksUpserted: report.TasksUpserted);
    }

    private ISqlite? TryResolveSqliteNeuron(string? pathOrConnectionKey)
    {
        if (string.IsNullOrWhiteSpace(pathOrConnectionKey))
        {
            return null;
        }

        if (pathOrConnectionKey.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase))
        {
            var key = pathOrConnectionKey["sqlite:".Length..].Trim();
            return Brain.Get<ISqlite>(key);
        }

        return null;
    }
}
