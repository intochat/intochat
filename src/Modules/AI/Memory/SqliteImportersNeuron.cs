using DigitalBrain.Access;
using DigitalBrain.Invocation;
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
    static SqliteImportersNeuron() => RuntimeProtocol.Register(WorkJsonContext.Default);

    internal static readonly IMemoryArchiveSource[] DefaultSources = [new CalendarArchiveSource(), new PlaudArchiveSource()];
    private readonly ISqliteArchiveFactory _archives;
    private readonly IMemoryArchiveSource[] _sources;
    private readonly EdgeAuthority? _edgeAuthority;
    private readonly ILogger _logger;

    public SqliteImportersNeuron(FileAttachmentStore? files = null, EdgeAuthority? edgeAuthority = null, ILogger<SqliteImportersNeuron>? logger = null, ILoggerFactory? loggerFactory = null)
        : this(files, edgeAuthority, null, null, logger, loggerFactory) { }

    internal SqliteImportersNeuron(
        FileAttachmentStore? files, EdgeAuthority? edgeAuthority, ISqliteArchiveFactory? archiveFactory,
        IEnumerable<IMemoryArchiveSource>? archiveSources, ILogger<SqliteImportersNeuron>? logger = null, ILoggerFactory? loggerFactory = null)
    {
        _edgeAuthority = edgeAuthority;
        _archives = archiveFactory ?? new SqliteArchiveFactory(files);
        _sources = archiveSources is { } s && s.Any() ? [.. s] : [new CalendarArchiveSource(loggerFactory?.CreateLogger<CalendarArchiveSource>()), new PlaudArchiveSource()];
        _logger = (ILogger?)logger ?? NullLogger<SqliteImportersNeuron>.Instance;
    }

    public async Task<ImportRecognition> Recognize(string attachmentId, string? expectedImporterId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        await using var archive = await OpenArchiveAsync(attachmentId, ct).ConfigureAwait(true);
        var schema = await archive.InspectSchemaAsync(ct).ConfigureAwait(true);
        var source = _sources.FirstOrDefault(s => (string.IsNullOrWhiteSpace(expectedImporterId) || string.Equals(s.Id, expectedImporterId, StringComparison.OrdinalIgnoreCase)) && s.CanImport(schema));
        return source is null
            ? new ImportRecognition(false, null, 0, schema.Tables)
            : new ImportRecognition(true, source.Id, await source.CountAsync(archive, schema, ct).ConfigureAwait(true), schema.Tables, source.Noun);
    }

    public async Task<int> Import(string attachmentId, string fileName, string importerId, string conversationKey, string? ownerScriptId = null, CancellationToken ct = default)
    {
        var (source, archive, schema) = await OpenValidatedArchiveAsync(attachmentId, fileName, importerId, conversationKey, ct).ConfigureAwait(true);
        await using var _ = archive;
        using var moduleScope = EnterModuleScope();
        var (chat, work, memory, graph, owner) = ResolveImportActors(conversationKey, ownerScriptId, source);
        WorkSnapshot? job = null;
        try
        {
            var total = await source.CountAsync(archive, schema, ct).ConfigureAwait(true);
            var existing = await work.Inspect(WorkId.From(owner, attachmentId), ct).ConfigureAwait(true);
            if (existing is { IsCancelled: true } or { IsCompleted: true }) { return existing.Done; }

            job = existing?.TypedPhase is WorkPhaseState.RunningPhase ? existing : await work.Begin(owner, attachmentId, fileName, total, conversationKey, ct).ConfigureAwait(true);
            var domainJob = new MemoryImportJob(WorkId.From(owner, attachmentId), attachmentId, fileName, source.Id, conversationKey, owner, total, job.Cursor, job.Done);
            if (domainJob.Done == 0 && domainJob.Cursor == 0) { await source.PrepareAsync(graph, ct).ConfigureAwait(true); }
            if (!await RunImportLoopAsync(source, archive, schema, graph, memory, work, chat, domainJob, ct).ConfigureAwait(true)) { return domainJob.Done; }

            await FlushGraphCheckpointAsync(graph, fileName, ct).ConfigureAwait(true);
            domainJob.Complete();
            await work.Complete(domainJob.WorkId, ct).ConfigureAwait(true);
            await chat.PostReply("ino", $"Finished importing **{fileName}**: {domainJob.Done} {source.Noun} are now stored in durable memory grains and indexed.", ct: ct).ConfigureAwait(true);
            return domainJob.Done;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { await HandleImportErrorAsync(source, job, work, chat, fileName, ex, ct).ConfigureAwait(true); throw; }
    }

    public async Task<SqliteImportStepResult> ImportPage(
        string attachmentId, string fileName, string importerId, string conversationKey, string? ownerScriptId = null, CancellationToken ct = default)
    {
        var (source, archive, schema) = await OpenValidatedArchiveAsync(attachmentId, fileName, importerId, conversationKey, ct).ConfigureAwait(true);
        await using var _ = archive;
        using var moduleScope = EnterModuleScope();
        var (chat, work, memory, graph, owner) = ResolveImportActors(conversationKey, ownerScriptId, source);
        SqliteImportStepResult Result(int done, int total, bool hasMore, bool cancelled = false) => new(attachmentId, fileName, source.Id, conversationKey, owner, done, total, hasMore, cancelled);

        WorkSnapshot? job = null;
        try
        {
            var existing = await work.Inspect(WorkId.From(owner, attachmentId), ct).ConfigureAwait(true);
            var total = existing is { Total: > 0 } ? existing.Total : await source.CountAsync(archive, schema, ct).ConfigureAwait(true);
            if (existing is { IsCancelled: true } or { IsCompleted: true }) { return Result(existing.Done, total, false, existing.IsCancelled); }

            job = existing?.TypedPhase is WorkPhaseState.RunningPhase ? existing : await work.Begin(owner, attachmentId, fileName, total, conversationKey, ct).ConfigureAwait(true);
            if (job.Done == 0 && job.Cursor == 0) { await source.PrepareAsync(graph, ct).ConfigureAwait(true); }
            ct.ThrowIfCancellationRequested();
            return await ExecutePageStepAsync(source, archive, schema, graph, memory, work, chat, job, total, fileName, Result, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await HandleImportErrorAsync(source, job, work, chat, fileName, ex, ct).ConfigureAwait(true);
            throw;
        }
    }

    private IDisposable? EnterModuleScope() => _edgeAuthority?.Enter(_edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    private Task<SqliteArchive> OpenArchiveAsync(string attachmentId, CancellationToken ct) => _archives.OpenAsync(
        Id.Brain, attachmentId, () => { using var _ = EnterModuleScope(); return Brain.Get<IAttachments>(); }, ct);

    private async Task<(IMemoryArchiveSource Source, SqliteArchive Archive, SqliteSchema Schema)> OpenValidatedArchiveAsync(
        string attachmentId, string fileName, string importerId, string conversationKey, CancellationToken ct)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(importerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);

        var source = _sources.FirstOrDefault(s => string.Equals(s.Id, importerId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown SQLite importer '{importerId}'.", nameof(importerId));
        var archive = await OpenArchiveAsync(attachmentId, ct).ConfigureAwait(true);
        var schema = await archive.InspectSchemaAsync(ct).ConfigureAwait(true);
        if (!source.CanImport(schema))
        {
            await archive.DisposeAsync().ConfigureAwait(true);
            throw new InvalidOperationException($"Attachment '{fileName}' does not match '{source.Id}' SQLite schema.");
        }
        return (source, archive, schema);
    }

    private (IConversation Chat, IWork Work, IPersonalMemory Memory, IRelateGraph? Graph, string Owner) ResolveImportActors(
        string conversationKey, string? ownerScriptId, IMemoryArchiveSource source)
        => (Brain.Get<IConversation>(conversationKey), Brain.Get<IWork>(), Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey),
            Context.ClassOf(IRelateGraph.TypeName) is not null ? Brain.Get<IRelateGraph>() : null,
            string.IsNullOrWhiteSpace(ownerScriptId) ? source.DefaultOwnerId : ownerScriptId.Trim());

    private async Task<bool> RunImportLoopAsync(
        IMemoryArchiveSource source, SqliteArchive archive, SqliteSchema schema, IRelateGraph? graph,
        IPersonalMemory memory, IWork work, IConversation chat, MemoryImportJob domainJob, CancellationToken ct)
    {
        await foreach (var page in source.ReadPagesAsync(archive, schema, graph, domainJob.Cursor, ct).ConfigureAwait(true))
        {
            if (await work.Inspect(domainJob.WorkId, ct).ConfigureAwait(true) is { IsCancelled: true })
            {
                domainJob.Cancel();
                await chat.PostReply("ino", $"Import of **{domainJob.FileName}** cancelled at {domainJob.Done}/{domainJob.Total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                return false;
            }
            domainJob.Advance(page.RowCount, page.NextCursor);
            if (page.Items.Length > 0) { await MemoryBatchWriter.WritePageAsync(memory, page, graph, ct).ConfigureAwait(true); }
            if (page.RowCount > 0) { await work.Advance(domainJob.WorkId, domainJob.Done, domainJob.Cursor, ct).ConfigureAwait(true); }
            if (page.RowCount > 0 && page.HasMore && domainJob.ShouldReportProgress(source.PageSize))
            {
                await chat.PostReply("ino", $"Progress importing **{domainJob.FileName}**: {domainJob.Done}/{domainJob.Total} {source.Noun}.", ct: ct).ConfigureAwait(true);
            }
        }
        return true;
    }

    private async Task<SqliteImportStepResult> ExecutePageStepAsync(
        IMemoryArchiveSource source, SqliteArchive archive, SqliteSchema schema, IRelateGraph? graph,
        IPersonalMemory memory, IWork work, IConversation chat, WorkSnapshot job, int total, string fileName,
        Func<int, int, bool, bool, SqliteImportStepResult> resultFactory, CancellationToken ct)
    {
        var page = await source.ReadPageAsync(archive, schema, graph, job.Cursor, ct).ConfigureAwait(true);
        if (await work.Inspect(job.WorkId, ct).ConfigureAwait(true) is { IsCancelled: true })
        {
            await chat.PostReply("ino", $"Import of **{fileName}** cancelled at {job.Done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
            return resultFactory(job.Done, total, false, true);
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
            return resultFactory(done, total, true, false);
        }

        await FlushGraphCheckpointAsync(graph, fileName, ct).ConfigureAwait(true);
        await work.Complete(job.WorkId, ct).ConfigureAwait(true);
        await chat.PostReply("ino", $"Finished importing **{fileName}**: {done} {source.Noun} are now stored in durable memory grains and indexed.", ct: ct).ConfigureAwait(true);
        return resultFactory(done, total, false, false);
    }

    private async Task FlushGraphCheckpointAsync(IRelateGraph? graph, string fileName, CancellationToken ct)
    {
        if (graph is null) { return; }
        try { await graph.FlushCheckpointAsync(ct).ConfigureAwait(true); }
        catch (Exception flushEx) when (flushEx is not OperationCanceledException) { LogCheckpointSkipped(_logger, flushEx, fileName); }
    }

    private async Task HandleImportErrorAsync(IMemoryArchiveSource source, WorkSnapshot? job, IWork work, IConversation chat, string fileName, Exception ex, CancellationToken ct)
    {
        LogImporterFailed(_logger, ex, source.Id, fileName);
        if (job is not null) { await work.Fail(job.WorkId, ex.Message, ct).ConfigureAwait(true); }
        await chat.PostReply("ino", $"Import of **{fileName}** stopped: {ex.Message}", ct: ct).ConfigureAwait(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB final checkpoint skipped for {FileName}")]
    private static partial void LogCheckpointSkipped(ILogger logger, Exception error, string fileName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SqliteImportersNeuron ({SourceId}) failed for {FileName}")]
    private static partial void LogImporterFailed(ILogger logger, Exception error, string sourceId, string fileName);
}
