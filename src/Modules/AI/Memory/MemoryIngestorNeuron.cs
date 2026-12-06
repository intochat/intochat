using System.Collections.Concurrent;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.Sqlite;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Kernel-side personal memory ingestor neuron. Runs inside the active brain (<see cref="Neuron.Id"/>)
/// so <see cref="IVectorMemoryIndex"/>, <see cref="IRelateGraph"/>, <see cref="IAgentContext"/>
/// (<c>context/personal.standing</c>), and <see cref="ITasks"/> are all live and brain-scoped.
/// Follows Orleans "Start -> Monitor -> Complete" via <see cref="StartImport"/> and <see cref="GetImportStatus"/>.
/// </summary>
[Neuron("ai.memory-ingestor")]
internal sealed class MemoryIngestorNeuron(
    IVectorMemoryIndex vectorIndex,
    IImportArtifactStore artifactStore,
    EdgeAuthority edgeAuthority,
    TimeProvider timeProvider,
    ILogger<MemoryIngestorNeuron> logger) : Neuron, IMemoryIngestor
{
    private readonly ConcurrentDictionary<string, IngestJobStatus> _jobs = new(StringComparer.Ordinal);

    public async Task<MemoryIngestReport> ImportSqliteExports(string? calendarPath, string? plaudPath)
    {
        var brainId = Id.Brain.Value;
        var resolvedCalendar = calendarPath is not null
            ? await artifactStore.ResolvePathAsync(brainId, calendarPath, ExportKind.CalendarSqlite)
            : null;
        var resolvedPlaud = plaudPath is not null
            ? await artifactStore.ResolvePathAsync(brainId, plaudPath, ExportKind.PlaudSqlite)
            : null;

        return await ExecuteImportAsync(brainId, resolvedCalendar, resolvedPlaud);
    }

    public Task<IngestJobStatus> StartImport(ImportSource[] sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var brainId = Id.Brain.Value;
        var jobId = Guid.NewGuid().ToString("N");
        var startedAt = timeProvider.GetUtcNow();
        var initial = new IngestJobStatus(jobId, brainId, "Running", StartedAtUtc: startedAt);
        _jobs[jobId] = initial;

        // Resolve brain-scoped neuron handles on the grain turn before offloading heavy I/O.
        var graph = Brain.Get<IRelateGraph>();
        var standingContext = Brain.Get<IAgentContext>("context/personal.standing");
        var tasks = Brain.Get<ITasks>();

        // Start async ingestion while returning the job handle immediately (Orleans Start -> Monitor -> Complete).
        _ = RunImportBackgroundAsync(jobId, brainId, startedAt, sources, graph, standingContext, tasks);

        return Task.FromResult(initial);
    }

    private async Task RunImportBackgroundAsync(
        string jobId,
        string brainId,
        DateTimeOffset startedAt,
        ImportSource[] sources,
        IRelateGraph graph,
        IAgentContext standingContext,
        ITasks tasks)
    {
        using var scope = edgeAuthority.Enter(edgeAuthority.Module("ai", Id.Brain));
        try
        {
            string? calendarPath = null;
            string? plaudPath = null;
            foreach (var source in sources)
            {
                var resolved = await artifactStore.ResolvePathAsync(brainId, source.ArtifactId, source.Kind);
                if (source.Kind == ExportKind.CalendarSqlite && !string.IsNullOrWhiteSpace(resolved))
                {
                    calendarPath = resolved;
                }
                else if (source.Kind == ExportKind.PlaudSqlite && !string.IsNullOrWhiteSpace(resolved))
                {
                    plaudPath = resolved;
                }
            }

            var report = await ExecuteImportCoreAsync(brainId, calendarPath, plaudPath, graph, standingContext, tasks);
            _jobs[jobId] = new IngestJobStatus(
                JobId: jobId,
                BrainId: brainId,
                State: "Completed",
                Report: report,
                StartedAtUtc: startedAt,
                CompletedAtUtc: timeProvider.GetUtcNow());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Personal memory import job {JobId} failed for brain {BrainId}.", jobId, brainId);
            _jobs[jobId] = new IngestJobStatus(
                JobId: jobId,
                BrainId: brainId,
                State: "Failed",
                Error: ex.Message,
                StartedAtUtc: startedAt,
                CompletedAtUtc: timeProvider.GetUtcNow());
        }
    }

    public Task<IngestJobStatus?> GetImportStatus(string jobId)
    {
        if (string.IsNullOrWhiteSpace(jobId))
        {
            return Task.FromResult<IngestJobStatus?>(null);
        }

        return Task.FromResult(_jobs.TryGetValue(jobId.Trim(), out var status) ? status : null);
    }

    private Task<MemoryIngestReport> ExecuteImportAsync(string brainId, string? calendarPath, string? plaudPath)
    {
        var graph = Brain.Get<IRelateGraph>();
        var standingContext = Brain.Get<IAgentContext>("context/personal.standing");
        var tasks = Brain.Get<ITasks>();
        return ExecuteImportCoreAsync(brainId, calendarPath, plaudPath, graph, standingContext, tasks);
    }

    private async Task<MemoryIngestReport> ExecuteImportCoreAsync(
        string brainId,
        string? calendarPath,
        string? plaudPath,
        IRelateGraph graph,
        IAgentContext standingContext,
        ITasks tasks)
    {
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
