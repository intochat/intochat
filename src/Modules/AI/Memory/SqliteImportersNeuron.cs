using DigitalBrain.Access;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

[Neuron("ai.sqlite-importers")]
internal sealed class SqliteImportersNeuron : Neuron, ISqliteImporters
{
    static SqliteImportersNeuron() => DigitalBrain.Invocation.RuntimeProtocol.Register(WorkJsonContext.Default);

    internal static readonly IMemoryArchiveSource[] DefaultSources = [new CalendarArchiveSource(), new PlaudArchiveSource()];
    private readonly ISqliteArchiveFactory _archives;
    private readonly IMemoryArchiveSource[] _sources;
    private readonly EdgeAuthority? _edgeAuthority;

    public SqliteImportersNeuron(FileAttachmentStore? files = null, EdgeAuthority? edgeAuthority = null)
        : this(files, edgeAuthority, null, null) { }

    internal SqliteImportersNeuron(FileAttachmentStore? files, EdgeAuthority? edgeAuthority, ISqliteArchiveFactory? archiveFactory, IEnumerable<IMemoryArchiveSource>? archiveSources)
        => (_edgeAuthority, _archives, _sources) = (edgeAuthority, archiveFactory ?? new SqliteArchiveFactory(files), archiveSources is { } s && s.Any() ? [.. s] : DefaultSources);

    private IDisposable? EnterModuleScope() => _edgeAuthority?.Enter(_edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    private Task<SqliteArchive> OpenArchiveAsync(string attachmentId, CancellationToken ct) => _archives.OpenAsync(
        Id.Brain, attachmentId, () => { using var _ = EnterModuleScope(); return Brain.Get<IAttachments>(); }, ct);

    public async Task<ImportRecognition> Recognize(string attachmentId, string? expectedImporterId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);

        var archive = await OpenArchiveAsync(attachmentId, ct).ConfigureAwait(true);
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
        var archive = await OpenArchiveAsync(attachmentId, ct).ConfigureAwait(true);
        var schema = await archive.InspectSchemaAsync(ct).ConfigureAwait(true);
        if (!source.CanImport(schema)) { throw new InvalidOperationException($"Attachment '{fileName}' does not match '{source.Id}' SQLite schema."); }

        using var moduleScope = EnterModuleScope();
        var (chat, work, memory) = (Brain.Get<IConversation>(conversationKey), Brain.Get<IWork>(), Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey));
        var graph = Context.ClassOf(IRelateGraph.TypeName) is not null ? Brain.Get<IRelateGraph>() : null;
        var owner = string.IsNullOrWhiteSpace(ownerScriptId) ? source.DefaultOwnerId : ownerScriptId.Trim();

        WorkSnapshot? job = null;
        try
        {
            var total = await source.CountAsync(archive, schema, ct).ConfigureAwait(true);
            var existing = await work.Inspect(WorkId.From(owner, attachmentId), ct).ConfigureAwait(true);
            if (existing is { IsCancelled: true } or { IsCompleted: true }) { return existing.Done; }

            job = existing?.TypedPhase is WorkPhaseState.RunningPhase ? existing : await work.Begin(owner, attachmentId, fileName, total, conversationKey, ct).ConfigureAwait(true);
            if (job.Done == 0 && job.Cursor == 0) { await source.PrepareAsync(graph, ct).ConfigureAwait(true); }

            var done = job.Done;
            var cursor = job.Cursor;
            var pageTask = source.ReadPageAsync(archive, schema, graph, cursor, ct);

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var page = await pageTask.ConfigureAwait(true);

                if (await work.Inspect(job.WorkId, ct).ConfigureAwait(true) is { IsCancelled: true })
                {
                    await chat.PostReply("ino", $"Import of **{fileName}** cancelled at {done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                    return done;
                }

                var hasNext = page.RowCount > 0 && page.HasMore;
                var nextPageTask = hasNext ? source.ReadPageAsync(archive, schema, graph, page.NextCursor, ct) : null;

                done += page.RowCount;
                if (page.Items.Length > 0) { await memory.SaveBatch(page.Items, page.Entities, page.Links, ct).ConfigureAwait(true); }
                if (page.RowCount > 0) { await work.Advance(job.WorkId, done, page.NextCursor, ct).ConfigureAwait(true); }

                if (hasNext)
                {
                    if (Math.Max(1, done / Math.Max(1, source.PageSize)) % 4 == 0 && total > source.PageSize)
                    {
                        await chat.PostReply("ino", $"Progress importing **{fileName}**: {done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                    }
                    pageTask = nextPageTask!;
                    continue;
                }

                await work.Complete(job.WorkId, ct).ConfigureAwait(true);
                await chat.PostReply("ino", $"Finished importing **{fileName}**: {done} {source.Noun} are now stored in durable memory grains and indexed.", ct: ct).ConfigureAwait(true);
                return done;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GetLogger().LogSwallowed(ex, $"SqliteImportersNeuron ({source.Id}) failed for {fileName}");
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
        var archive = await OpenArchiveAsync(attachmentId, ct).ConfigureAwait(true);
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
            var total = await source.CountAsync(archive, schema, ct).ConfigureAwait(true);
            var existing = await work.Inspect(WorkId.From(owner, attachmentId), ct).ConfigureAwait(true);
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
            if (page.Items.Length > 0) { await memory.SaveBatch(page.Items, page.Entities, page.Links, ct).ConfigureAwait(true); }
            if (page.RowCount > 0) { await work.Advance(job.WorkId, done, page.NextCursor, ct).ConfigureAwait(true); }

            if (page.RowCount > 0 && page.HasMore)
            {
                if (Math.Max(1, done / Math.Max(1, source.PageSize)) % 4 == 0 && total > source.PageSize)
                {
                    await chat.PostReply("ino", $"Progress importing **{fileName}**: {done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                }
                return Result(done, total, hasMore: true);
            }

            await work.Complete(job.WorkId, ct).ConfigureAwait(true);
            await chat.PostReply("ino", $"Finished importing **{fileName}**: {done} {source.Noun} are now stored in durable memory grains and indexed.", ct: ct).ConfigureAwait(true);
            return Result(done, total, hasMore: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GetLogger().LogSwallowed(ex, $"SqliteImportersNeuron ({source.Id}) failed for {fileName}");
            if (job is not null) { await work.Fail(job.WorkId, ex.Message, ct).ConfigureAwait(true); }
            await chat.PostReply("ino", $"Import of **{fileName}** stopped: {ex.Message}", ct: ct).ConfigureAwait(true);
            throw;
        }
    }
}
