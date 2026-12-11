using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed record ImportCommand(
    IBrain Brain,
    BrainId BrainId,
    IMemoryArchiveSource Source,
    SqliteArchive Archive,
    SqliteSchema Schema,
    MemoryImportJob Job,
    bool HasRelateGraph);

internal sealed class MemoryImportQueue
{
    private readonly Channel<ImportCommand> _channel = Channel.CreateUnbounded<ImportCommand>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    public ValueTask EnqueueAsync(ImportCommand command, CancellationToken ct = default)
        => _channel.Writer.WriteAsync(command, ct);

    public IAsyncEnumerable<ImportCommand> ReadAllAsync(CancellationToken ct)
        => _channel.Reader.ReadAllAsync(ct);
}

internal sealed class MemoryImportWorker(
    MemoryImportQueue queue,
    ILogger<MemoryImportWorker> logger,
    EdgeAuthority? edgeAuthority = null) : BackgroundService
{
    private const int SaveBatchChunkSize = 16;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var cmd in queue.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            await ProcessCommandAsync(cmd, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ProcessCommandAsync(ImportCommand cmd, CancellationToken ct)
    {
        using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, cmd.BrainId));
        var chat = cmd.Brain.Get<IConversation>(cmd.Job.ConversationKey);
        var work = cmd.Brain.Get<IWork>();
        var memory = cmd.Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey);
        var graph = cmd.HasRelateGraph ? cmd.Brain.Get<IRelateGraph>() : null;
        var job = cmd.Job;

        try
        {
            if (job.Done == 0 && job.Cursor == 0)
            {
                await cmd.Source.PrepareAsync(graph, ct).ConfigureAwait(false);
            }

            await foreach (var page in cmd.Source.ReadPagesAsync(cmd.Archive, cmd.Schema, graph, job.Cursor, ct).ConfigureAwait(false))
            {
                if (await work.Inspect(job.WorkId, ct).ConfigureAwait(false) is { IsCancelled: true })
                {
                    job.Cancel();
                    await chat.PostReply("ino", $"Import of **{job.FileName}** cancelled at {job.Done}/{job.Total} {cmd.Source.Noun}.", ct: ct).ConfigureAwait(false);
                    return;
                }

                job.Advance(page.RowCount, page.NextCursor);
                if (page.Items.Length > 0)
                {
                    await SavePageInChunksAsync(memory, page, ct).ConfigureAwait(false);
                }

                if (page.RowCount > 0)
                {
                    await work.Advance(job.WorkId, job.Done, job.Cursor, ct).ConfigureAwait(false);
                }

                if (page.RowCount > 0 && page.HasMore && job.ShouldReportProgress(cmd.Source.PageSize))
                {
                    await chat.PostReply("ino", $"Progress importing **{job.FileName}**: {job.Done}/{job.Total} {cmd.Source.Noun}.", ct: ct).ConfigureAwait(false);
                }
            }

            job.Complete();
            await work.Complete(job.WorkId, ct).ConfigureAwait(false);
            await chat.PostReply("ino", $"Finished importing **{job.FileName}**: {job.Done} {cmd.Source.Noun} are now stored in durable memory grains and indexed.", ct: ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            job.Fail(ex.Message);
            logger.LogError(ex, "MemoryImportWorker ({ImporterId}) failed for {FileName}", cmd.Source.Id, job.FileName);
            await work.Fail(job.WorkId, ex.Message, ct).ConfigureAwait(false);
            await chat.PostReply("ino", $"Import of **{job.FileName}** stopped: {ex.Message}", ct: ct).ConfigureAwait(false);
        }
    }

    internal static async Task SavePageInChunksAsync(IPersonalMemory memory, MemoryArchivePage page, CancellationToken ct)
    {
        if (page.Items.Length <= SaveBatchChunkSize)
        {
            await memory.SaveBatch(page.Items, page.Entities, page.Links, ct).ConfigureAwait(false);
            return;
        }

        for (var offset = 0; offset < page.Items.Length; offset += SaveBatchChunkSize)
        {
            var chunk = page.Items[offset..Math.Min(offset + SaveBatchChunkSize, page.Items.Length)];
            var entities = offset == 0 ? page.Entities : null;
            var links = offset == 0 ? page.Links : null;
            await memory.SaveBatch(chunk, entities, links, ct).ConfigureAwait(false);
        }
    }
}
