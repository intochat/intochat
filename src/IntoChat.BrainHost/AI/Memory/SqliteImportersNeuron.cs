using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Invocation;
using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI;
using IntoChat.Modules.RelateDb;
using IntoChat.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Memory;

[Neuron("ai.sqlite-importers")]
internal sealed partial class SqliteImportersNeuron : Neuron, ISqliteImporters
{
    static SqliteImportersNeuron() => RuntimeProtocol.Register(OrchestrationJsonContext.Default);

    internal static readonly IMemoryArchiveSource[] DefaultSources = [new CalendarArchiveSource(), new PlaudArchiveSource()];
    private readonly ISqliteArchiveFactory _archives;
    private readonly IMemoryArchiveSource[] _sources;
    private readonly CallerAuthority? _edgeAuthority;
    private readonly IServiceProvider? _services;
    private readonly ILogger _logger;

    public SqliteImportersNeuron(FileAttachmentStore? files = null, CallerAuthority? edgeAuthority = null, ILogger<SqliteImportersNeuron>? logger = null, ILoggerFactory? loggerFactory = null, IServiceProvider? services = null)
        : this(files, edgeAuthority, null, null, logger, loggerFactory, services) { }

    internal SqliteImportersNeuron(
        FileAttachmentStore? files, CallerAuthority? edgeAuthority, ISqliteArchiveFactory? archiveFactory,
        IEnumerable<IMemoryArchiveSource>? archiveSources, ILogger<SqliteImportersNeuron>? logger = null, ILoggerFactory? loggerFactory = null, IServiceProvider? services = null)
    {
        _edgeAuthority = edgeAuthority;
        _services = services;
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
        await using var archiveScope = archive;
        using var moduleScope = EnterModuleScope();
        var (convKey, orchestrator, memory, graph, owner) = ResolveImportActors(conversationKey, ownerScriptId, source);
        Orchestration? job = null;
        try
        {
            var total = await source.CountAsync(archive, schema, ct).ConfigureAwait(true);
            var id = OrchestrationId.From(owner, attachmentId);
            var existing = await orchestrator.Inspect(id, ct).ConfigureAwait(true);
            if (existing is { IsCancelled: true } or { IsCompleted: true }) { return existing.DoneSteps; }

            job = existing?.Phase == TaskPhase.Running ? existing : await orchestrator.Start(owner, attachmentId, fileName, conversationKey, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, fileName, TotalSteps: Math.Max(1, total))], ct: ct).ConfigureAwait(true);
            var domainJob = new MemoryImportJob(id, attachmentId, fileName, source.Id, conversationKey, owner, total, ParseCursor(job), job.DoneSteps);
            if (domainJob.Done == 0 && domainJob.Cursor == 0) { await source.PrepareAsync(graph, ct).ConfigureAwait(true); }
            if (!await RunImportLoopAsync(source, archive, schema, graph, memory, convKey, domainJob, ct).ConfigureAwait(true)) { return domainJob.Done; }

            await FlushGraphCheckpointAsync(graph, fileName, ct).ConfigureAwait(true);
            domainJob.Complete();
            _ = await Brain.Get<IOrchestrator>(domainJob.WorkId).UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: domainJob.Done), ct).ConfigureAwait(true);
            await PostReplyAsync(convKey, $"Finished importing **{fileName}**: {domainJob.Done} {source.Noun} are now stored in durable memory grains and indexed.", ct).ConfigureAwait(true);
            return domainJob.Done;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { await HandleImportErrorAsync(source, job, convKey, fileName, ex, ct).ConfigureAwait(true); throw; }
    }

    public async Task<SqliteImportStepResult> ImportPage(
        string attachmentId, string fileName, string importerId, string conversationKey, string? ownerScriptId = null, CancellationToken ct = default)
    {
        var (source, archive, schema) = await OpenValidatedArchiveAsync(attachmentId, fileName, importerId, conversationKey, ct).ConfigureAwait(true);
        await using var pageArchiveScope = archive;
        using var moduleScope = EnterModuleScope();
        var (convKey, orchestrator, memory, graph, owner) = ResolveImportActors(conversationKey, ownerScriptId, source);
        SqliteImportStepResult Result(int done, int total, bool hasMore, bool cancelled = false) => new(attachmentId, fileName, source.Id, conversationKey, owner, done, total, hasMore, cancelled);

        Orchestration? job = null;
        try
        {
            var id = OrchestrationId.From(owner, attachmentId);
            var existing = await orchestrator.Inspect(id, ct).ConfigureAwait(true);
            var total = existing is { TotalSteps: > 0 } ? existing.TotalSteps : await source.CountAsync(archive, schema, ct).ConfigureAwait(true);
            if (existing is { IsCancelled: true } or { IsCompleted: true }) { return Result(existing.DoneSteps, total, false, existing.IsCancelled); }

            job = existing?.Phase == TaskPhase.Running ? existing : await orchestrator.Start(owner, attachmentId, fileName, conversationKey, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, fileName, TotalSteps: Math.Max(1, total))], ct: ct).ConfigureAwait(true);
            if (job.DoneSteps == 0 && ParseCursor(job) == 0) { await source.PrepareAsync(graph, ct).ConfigureAwait(true); }
            ct.ThrowIfCancellationRequested();
            return await ExecutePageStepAsync(source, archive, schema, graph, memory, convKey, job, total, fileName, Result, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await HandleImportErrorAsync(source, job, convKey, fileName, ex, ct).ConfigureAwait(true);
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

    private (string ConvKey, IOrchestrator Orchestrator, IPersonalMemory Memory, IRelateGraph? Graph, string Owner) ResolveImportActors(
        string conversationKey, string? ownerScriptId, IMemoryArchiveSource source)
        => (conversationKey, Brain.Get<IOrchestrator>(), Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey),
            Context.ClassOf(IRelateGraph.TypeName) is not null ? Brain.Get<IRelateGraph>() : null,
            string.IsNullOrWhiteSpace(ownerScriptId) ? source.DefaultOwnerId : ownerScriptId.Trim());

    private static long ParseCursor(Orchestration job)
        => long.TryParse(job.Tasks.FirstOrDefault()?.Summary, out var cursor) ? cursor : 0L;

    private Task PostReplyAsync(string convKey, string text, CancellationToken ct)
        => ChatRuntimeDispatcher.DispatchAsync(
            _services,
            ChatDefaults.ThreadId(Id.Brain, convKey),
            new PostChatAssistantReply(convKey, ChatDefaults.DefaultAgentId, text),
            ct);

    private async Task<bool> RunImportLoopAsync(
        IMemoryArchiveSource source, SqliteArchive archive, SqliteSchema schema, IRelateGraph? graph,
        IPersonalMemory memory, string convKey, MemoryImportJob domainJob, CancellationToken ct)
    {
        var run = Brain.Get<IOrchestrator>(domainJob.WorkId);
        await foreach (var page in source.ReadPagesAsync(archive, schema, graph, domainJob.Cursor, ct).ConfigureAwait(true))
        {
            if (await run.Inspect(null, ct).ConfigureAwait(true) is { IsCancelled: true })
            {
                domainJob.Cancel();
                await PostReplyAsync(convKey, $"Import of **{domainJob.FileName}** cancelled at {domainJob.Done}/{domainJob.Total} {source.Noun}.", ct).ConfigureAwait(true);
                return false;
            }
            domainJob.Advance(page.RowCount, page.NextCursor);
            if (page.Items.Length > 0) { await MemoryBatchWriter.WritePageAsync(memory, page, graph, ct).ConfigureAwait(true); }
            if (page.RowCount > 0) { _ = await run.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: domainJob.Done, Summary: domainJob.Cursor.ToString()), ct).ConfigureAwait(true); }
            if (page.RowCount > 0 && page.HasMore && domainJob.ShouldReportProgress(source.PageSize))
            {
                await PostReplyAsync(convKey, $"Progress importing **{domainJob.FileName}**: {domainJob.Done}/{domainJob.Total} {source.Noun}.", ct).ConfigureAwait(true);
            }
        }
        return true;
    }

    private async Task<SqliteImportStepResult> ExecutePageStepAsync(
        IMemoryArchiveSource source, SqliteArchive archive, SqliteSchema schema, IRelateGraph? graph,
        IPersonalMemory memory, string convKey, Orchestration job, int total, string fileName,
        Func<int, int, bool, bool, SqliteImportStepResult> resultFactory, CancellationToken ct)
    {
        var run = Brain.Get<IOrchestrator>(job.Id);
        var page = await source.ReadPageAsync(archive, schema, graph, ParseCursor(job), ct).ConfigureAwait(true);
        if (await run.Inspect(null, ct).ConfigureAwait(true) is { IsCancelled: true })
        {
            await PostReplyAsync(convKey, $"Import of **{fileName}** cancelled at {job.DoneSteps}/{total} {source.Noun}.", ct).ConfigureAwait(true);
            return resultFactory(job.DoneSteps, total, false, true);
        }

        var done = job.DoneSteps + page.RowCount;
        if (page.Items.Length > 0) { await MemoryBatchWriter.WritePageAsync(memory, page, graph, ct).ConfigureAwait(true); }
        if (page.RowCount > 0) { _ = await run.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: done, Summary: page.NextCursor.ToString()), ct).ConfigureAwait(true); }
        if (page.RowCount > 0 && page.HasMore)
        {
            if (Math.Max(1, done / Math.Max(1, source.PageSize)) % 4 == 0 && total > source.PageSize)
            {
                await PostReplyAsync(convKey, $"Progress importing **{fileName}**: {done}/{total} {source.Noun}.", ct).ConfigureAwait(true);
            }
            return resultFactory(done, total, true, false);
        }

        await FlushGraphCheckpointAsync(graph, fileName, ct).ConfigureAwait(true);
        _ = await run.UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: done), ct).ConfigureAwait(true);
        await PostReplyAsync(convKey, $"Finished importing **{fileName}**: {done} {source.Noun} are now stored in durable memory grains and indexed.", ct).ConfigureAwait(true);
        return resultFactory(done, total, false, false);
    }

    private async Task FlushGraphCheckpointAsync(IRelateGraph? graph, string fileName, CancellationToken ct)
    {
        if (graph is null) { return; }
        try { await graph.FlushCheckpointAsync(ct).ConfigureAwait(true); }
        catch (Exception flushEx) when (flushEx is not OperationCanceledException) { LogCheckpointSkipped(_logger, flushEx, fileName); }
    }

    private async Task HandleImportErrorAsync(IMemoryArchiveSource source, Orchestration? job, string convKey, string fileName, Exception ex, CancellationToken ct)
    {
        LogImporterFailed(_logger, ex, source.Id, fileName);
        if (job is not null) { _ = await Brain.Get<IOrchestrator>(job.Id).UpdateTask(new OrchestrationTaskPatch(IOrchestrator.MainTaskId, TaskPhase.Failed, Error: ex.Message), ct).ConfigureAwait(true); }
        await PostReplyAsync(convKey, $"Import of **{fileName}** stopped: {ex.Message}", ct).ConfigureAwait(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB final checkpoint skipped for {FileName}")]
    private static partial void LogCheckpointSkipped(ILogger logger, Exception error, string fileName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SqliteImportersNeuron ({SourceId}) failed for {FileName}")]
    private static partial void LogImporterFailed(ILogger logger, Exception error, string sourceId, string fileName);
}
