using DigitalBrain.Access;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

[Neuron("ai.sqlite-importers")]
internal sealed partial class SqliteImportersNeuron : Neuron, ISqliteImporters
{
    static SqliteImportersNeuron() => DigitalBrain.Invocation.RuntimeProtocol.Register(WorkJsonContext.Default);

    internal static readonly IMemoryArchiveSource[] DefaultSources = [new CalendarArchiveSource(), new PlaudArchiveSource()];
    private readonly ISqliteArchiveFactory _archives;
    private readonly IMemoryArchiveSource[] _sources;
    private readonly EdgeAuthority? _edgeAuthority;
    private readonly ILogger _logger;

    public SqliteImportersNeuron(
        FileAttachmentStore? files = null,
        EdgeAuthority? edgeAuthority = null,
        ILogger<SqliteImportersNeuron>? logger = null,
        ILoggerFactory? loggerFactory = null)
        : this(files, edgeAuthority, null, null, logger, loggerFactory) { }

    internal SqliteImportersNeuron(
        FileAttachmentStore? files,
        EdgeAuthority? edgeAuthority,
        ISqliteArchiveFactory? archiveFactory,
        IEnumerable<IMemoryArchiveSource>? archiveSources,
        ILogger<SqliteImportersNeuron>? logger = null,
        ILoggerFactory? loggerFactory = null)
    {
        _edgeAuthority = edgeAuthority;
        _archives = archiveFactory ?? new SqliteArchiveFactory(files);
        _sources = archiveSources is { } s && s.Any()
            ? [.. s]
            : [new CalendarArchiveSource(loggerFactory?.CreateLogger<CalendarArchiveSource>()), new PlaudArchiveSource()];
        _logger = (ILogger?)logger ?? NullLogger<SqliteImportersNeuron>.Instance;
    }

    private IDisposable? EnterModuleScope() => _edgeAuthority?.Enter(_edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    private Task<SqliteArchive> OpenArchiveAsync(string attachmentId, CancellationToken ct) => _archives.OpenAsync(
        Id.Brain, attachmentId, () => { using var _ = EnterModuleScope(); return Brain.Get<IAttachments>(); }, ct);

    public async Task<ImportRecognition> Recognize(string attachmentId, string? expectedImporterId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);

        await using var archive = await OpenArchiveAsync(attachmentId, ct).ConfigureAwait(true);
        var schema = await archive.InspectSchemaAsync(ct).ConfigureAwait(true);

        var source = _sources.FirstOrDefault(s =>
            (string.IsNullOrWhiteSpace(expectedImporterId) || string.Equals(s.Id, expectedImporterId, StringComparison.OrdinalIgnoreCase))
            && s.CanImport(schema));

        return source is null
            ? new ImportRecognition(false, null, 0, schema.Tables)
            : new ImportRecognition(true, source.Id, await source.CountAsync(archive, schema, ct).ConfigureAwait(true), schema.Tables, source.Noun);
    }

    public async Task<int> Import(string attachmentId, string fileName, string importerId, string conversationKey, string? ownerScriptId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(importerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);

        var source = _sources.FirstOrDefault(s => string.Equals(s.Id, importerId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown SQLite importer '{importerId}'.", nameof(importerId));
        await using var archive = await OpenArchiveAsync(attachmentId, ct).ConfigureAwait(true);
        var schema = await archive.InspectSchemaAsync(ct).ConfigureAwait(true);
        if (!source.CanImport(schema)) { throw new InvalidOperationException($"Attachment '{fileName}' does not match '{source.Id}' SQLite schema."); }

        using var moduleScope = EnterModuleScope();
        var (chat, work, memory) = (Brain.Get<IConversation>(conversationKey), Brain.Get<IWork>(), Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey));
        var hasRelateGraph = Context.ClassOf(IRelateGraph.TypeName) is not null;
        var graph = hasRelateGraph ? Brain.Get<IRelateGraph>() : null;
        var owner = string.IsNullOrWhiteSpace(ownerScriptId) ? source.DefaultOwnerId : ownerScriptId.Trim();

        WorkSnapshot? job = null;
        try
        {
            var total = await source.CountAsync(archive, schema, ct).ConfigureAwait(true);
            var workId = WorkId.From(owner, attachmentId);
            var existing = await work.Inspect(workId, ct).ConfigureAwait(true);
            if (existing is { IsCancelled: true } or { IsCompleted: true }) { return existing.Done; }

            job = existing?.TypedPhase is WorkPhaseState.RunningPhase ? existing : await work.Begin(owner, attachmentId, fileName, total, conversationKey, ct).ConfigureAwait(true);
            var domainJob = new MemoryImportJob(workId, attachmentId, fileName, source.Id, conversationKey, owner, total, job.Cursor, job.Done);

            if (domainJob.Done == 0 && domainJob.Cursor == 0) { await source.PrepareAsync(graph, ct).ConfigureAwait(true); }

            await foreach (var page in source.ReadPagesAsync(archive, schema, graph, domainJob.Cursor, ct).ConfigureAwait(true))
            {
                if (await work.Inspect(domainJob.WorkId, ct).ConfigureAwait(true) is { IsCancelled: true })
                {
                    domainJob.Cancel();
                    await chat.PostReply("ino", $"Import of **{fileName}** cancelled at {domainJob.Done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                    return domainJob.Done;
                }

                domainJob.Advance(page.RowCount, page.NextCursor);
                if (page.Items.Length > 0) { await MemoryBatchWriter.WritePageAsync(memory, page, graph, ct).ConfigureAwait(true); }
                if (page.RowCount > 0) { await work.Advance(domainJob.WorkId, domainJob.Done, domainJob.Cursor, ct).ConfigureAwait(true); }

                if (page.RowCount > 0 && page.HasMore && domainJob.ShouldReportProgress(source.PageSize))
                {
                    await chat.PostReply("ino", $"Progress importing **{fileName}**: {domainJob.Done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                }
            }

            if (graph is not null)
            {
                try { await graph.FlushCheckpointAsync(ct).ConfigureAwait(true); }
                catch (Exception flushEx) when (flushEx is not OperationCanceledException)
                {
                    LogCheckpointSkipped(_logger, flushEx, fileName);
                }
            }

            domainJob.Complete();
            await work.Complete(domainJob.WorkId, ct).ConfigureAwait(true);
            await chat.PostReply("ino", $"Finished importing **{fileName}**: {domainJob.Done} {source.Noun} are now stored in durable memory grains and indexed.", ct: ct).ConfigureAwait(true);
            return domainJob.Done;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogImporterFailed(_logger, ex, source.Id, fileName);
            if (job is not null) { await work.Fail(job.WorkId, ex.Message, ct).ConfigureAwait(true); }
            await chat.PostReply("ino", $"Import of **{fileName}** stopped: {ex.Message}", ct: ct).ConfigureAwait(true);
            throw;
        }
    }

    public async Task<SqliteImportStepResult> ImportPage(
        string attachmentId, string fileName, string importerId, string conversationKey, string? ownerScriptId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(importerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);

        var source = _sources.FirstOrDefault(s => string.Equals(s.Id, importerId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown SQLite importer '{importerId}'.", nameof(importerId));
        await using var archive = await OpenArchiveAsync(attachmentId, ct).ConfigureAwait(true);
        var schema = await archive.InspectSchemaAsync(ct).ConfigureAwait(true);
        if (!source.CanImport(schema)) { throw new InvalidOperationException($"Attachment '{fileName}' does not match '{source.Id}' SQLite schema."); }

        using var moduleScope = EnterModuleScope();
        var (chat, work, memory) = (Brain.Get<IConversation>(conversationKey), Brain.Get<IWork>(), Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey));
        var graph = Context.ClassOf(IRelateGraph.TypeName) is not null ? Brain.Get<IRelateGraph>() : null;
        var owner = string.IsNullOrWhiteSpace(ownerScriptId) ? source.DefaultOwnerId : ownerScriptId.Trim();
        SqliteImportStepResult Result(int done, int total, bool hasMore, bool cancelled = false)
            => new(attachmentId, fileName, source.Id, conversationKey, owner, done, total, hasMore, cancelled);

        WorkSnapshot? job = null;
        try
        {
            var existing = await work.Inspect(WorkId.From(owner, attachmentId), ct).ConfigureAwait(true);
            var total = existing is { Total: > 0 } ? existing.Total : await source.CountAsync(archive, schema, ct).ConfigureAwait(true);
            if (existing is { IsCancelled: true } or { IsCompleted: true }) { return Result(existing.Done, total, false, existing.IsCancelled); }

            job = existing?.TypedPhase is WorkPhaseState.RunningPhase ? existing : await work.Begin(owner, attachmentId, fileName, total, conversationKey, ct).ConfigureAwait(true);
            if (job.Done == 0 && job.Cursor == 0) { await source.PrepareAsync(graph, ct).ConfigureAwait(true); }

            ct.ThrowIfCancellationRequested();
            var page = await source.ReadPageAsync(archive, schema, graph, job.Cursor, ct).ConfigureAwait(true);

            if (await work.Inspect(job.WorkId, ct).ConfigureAwait(true) is { IsCancelled: true })
            {
                await chat.PostReply("ino", $"Import of **{fileName}** cancelled at {job.Done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                return Result(job.Done, total, false, cancelled: true);
            }

            var done = job.Done + page.RowCount;
            if (page.Items.Length > 0) { await MemoryBatchWriter.WritePageAsync(memory, page, graph, ct).ConfigureAwait(true); }
            if (page.RowCount > 0) { await work.Advance(job.WorkId, done, page.NextCursor, ct).ConfigureAwait(true); }

            if (page.RowCount > 0 && page.HasMore)
            {
                if (Math.Max(1, done / Math.Max(1, source.PageSize)) % 4 == 0 && total > source.PageSize)
                {
                    await chat.PostReply("ino", $"Progress importing **{fileName}**: {done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                }
                return Result(done, total, hasMore: true);
            }

            if (graph is not null)
            {
                try { await graph.FlushCheckpointAsync(ct).ConfigureAwait(true); }
                catch (Exception flushEx) when (flushEx is not OperationCanceledException)
                {
                    LogCheckpointSkipped(_logger, flushEx, fileName);
                }
            }

            await work.Complete(job.WorkId, ct).ConfigureAwait(true);
            await chat.PostReply("ino", $"Finished importing **{fileName}**: {done} {source.Noun} are now stored in durable memory grains and indexed.", ct: ct).ConfigureAwait(true);
            return Result(done, total, hasMore: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogImporterFailed(_logger, ex, source.Id, fileName);
            if (job is not null) { await work.Fail(job.WorkId, ex.Message, ct).ConfigureAwait(true); }
            await chat.PostReply("ino", $"Import of **{fileName}** stopped: {ex.Message}", ct: ct).ConfigureAwait(true);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB final checkpoint skipped for {FileName}")]
    private static partial void LogCheckpointSkipped(ILogger logger, Exception error, string fileName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SqliteImportersNeuron ({SourceId}) failed for {FileName}")]
    private static partial void LogImporterFailed(ILogger logger, Exception error, string sourceId, string fileName);
}
