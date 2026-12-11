using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Native in-process DDD reactor (<c>ai.memory.ingestion</c>) that imports Calendar and Plaud <c>.sqlite</c> attachments
/// one bounded page per turn via <see cref="ISqliteImporters.ImportPage"/> and <see cref="SqliteImportPageCompleted"/>.
/// Guarantees every Orleans grain turn finishes in ~2-5s (well under the 30s grain call timeout) while persisting
/// <see cref="PendingSqliteImport"/> jobs so interrupted imports auto-resume from <c>WorkItemGrain</c>'s durable WAL cursor.
/// </summary>
[Neuron(NeuronType, State = "memory-ingestion")]
[Reacts(typeof(IConversation), typeof(UserMessagePosted))]
[Reacts(typeof(ISqliteImporters), typeof(SqliteImportPageCompleted))]
internal sealed class MemoryIngestionNeuron(
    EdgeAuthority? edgeAuthority = null,
    ILogger<MemoryIngestionNeuron>? logger = null) : Neuron<MemoryIngestionState>
{
    internal const string NeuronType = "ai.memory.ingestion";
    internal const string OwnerId = "ino/ino-memory-import";
    private const int MaxProcessedHistory = 256;

    private ILogger Logger => (ILogger?)logger ?? GetLogger();

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        await Context.Wires.EnsureBrainWide(typeof(AttachmentStored)).ConfigureAwait(true);

        foreach (var active in State.ActiveImports)
        {
            var pending = active;
            Defer(() => PumpPageAsync(pending));
        }
    }

    [On]
    public async Task On(UserMessagePosted posted)
    {
        ArgumentNullException.ThrowIfNull(posted);
        if (posted.TrustPosture == ThreadTrustPosture.CrossBrainShared
            || posted.Attachments is not { Length: > 0 })
        {
            return;
        }

        var conversationKey = IConversation.KeyOf(posted.Id);
        foreach (var attachment in posted.Attachments)
        {
            if (!AttachmentValidator.IsSqliteMediaType(attachment.MediaType))
            {
                continue;
            }

            await BeginIngestionAsync(attachment.Id, attachment.FileName, conversationKey, allowRetry: false).ConfigureAwait(true);
        }
    }

    [On]
    public Task On(AttachmentStored stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (!AttachmentValidator.IsSqliteMediaType(stored.MediaType))
        {
            return Task.CompletedTask;
        }

        var conversationKey = string.IsNullOrWhiteSpace(stored.ConversationKey) ? "conversations/main" : stored.ConversationKey;
        return BeginIngestionAsync(stored.AttachmentId, stored.FileName, conversationKey, allowRetry: true);
    }

    [On]
    public async Task On(SqliteImportPageCompleted completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        if (!completed.HasMore)
        {
            await RemoveActiveImportAsync(completed.AttachmentId).ConfigureAwait(true);
            return;
        }

        await PumpPageAsync(new PendingSqliteImport(
            completed.AttachmentId,
            completed.FileName,
            completed.ImporterId,
            completed.ConversationKey,
            completed.OwnerScriptId)).ConfigureAwait(true);
    }

    private async Task BeginIngestionAsync(string attachmentId, string fileName, string conversationKey, bool allowRetry)
    {
        if (string.IsNullOrWhiteSpace(attachmentId))
        {
            return;
        }

        var cleanId = attachmentId.Trim();
        if (!allowRetry && State.ProcessedAttachmentIds.Contains(cleanId, StringComparer.Ordinal))
        {
            return;
        }

        var nextProcessed = State.ProcessedAttachmentIds
            .Where(id => !string.Equals(id, cleanId, StringComparison.Ordinal))
            .Append(cleanId)
            .TakeLast(MaxProcessedHistory)
            .ToArray();

        try
        {
            using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
            var importers = Brain.Get<ISqliteImporters>();
            var chat = Brain.Get<IConversation>(conversationKey);
            var match = await importers.Recognize(cleanId).ConfigureAwait(true);
            await chat.PostReply("ino", match.Explain(fileName)).ConfigureAwait(true);
            if (!match.Matched)
            {
                await Store(State with
                {
                    Revision = State.Revision + 1,
                    ProcessedAttachmentIds = nextProcessed,
                }).ConfigureAwait(true);
                return;
            }

            var pending = new PendingSqliteImport(cleanId, fileName, match.ImporterId!, conversationKey, OwnerId);
            var nextActive = State.ActiveImports
                .Where(item => !string.Equals(item.AttachmentId, cleanId, StringComparison.Ordinal))
                .Append(pending)
                .ToArray();

            await Store(State with
            {
                Revision = State.Revision + 1,
                ProcessedAttachmentIds = nextProcessed,
                ActiveImports = nextActive,
            }).ConfigureAwait(true);

            await PumpPageAsync(pending).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogSwallowed(ex, $"MemoryIngestionNeuron failed starting SQLite import '{cleanId}' ({fileName}).");
            await RemoveActiveImportAsync(cleanId).ConfigureAwait(true);
        }
    }

    private async Task PumpPageAsync(PendingSqliteImport pending)
    {
        try
        {
            using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
            var step = await Brain.Get<ISqliteImporters>()
                .ImportPage(pending.AttachmentId, pending.FileName, pending.ImporterId, pending.ConversationKey, pending.OwnerScriptId)
                .ConfigureAwait(true);

            if (!step.HasMore)
            {
                await RemoveActiveImportAsync(pending.AttachmentId).ConfigureAwait(true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogSwallowed(ex, $"MemoryIngestionNeuron failed importing page for SQLite attachment '{pending.AttachmentId}' ({pending.FileName}).");
            await RemoveActiveImportAsync(pending.AttachmentId).ConfigureAwait(true);
        }
    }

    private async Task RemoveActiveImportAsync(string attachmentId)
    {
        if (!State.ActiveImports.Any(item => string.Equals(item.AttachmentId, attachmentId, StringComparison.Ordinal)))
        {
            return;
        }

        var remaining = State.ActiveImports
            .Where(item => !string.Equals(item.AttachmentId, attachmentId, StringComparison.Ordinal))
            .ToArray();
        await Store(State with
        {
            Revision = State.Revision + 1,
            ActiveImports = remaining,
        }).ConfigureAwait(true);
    }
}

public sealed record PendingSqliteImport(
    string AttachmentId,
    string FileName,
    string ImporterId,
    string ConversationKey,
    string OwnerScriptId);

public sealed record MemoryIngestionState
{
    public long Revision { get; init; }
    public string[] ProcessedAttachmentIds { get; init; } = [];
    public PendingSqliteImport[] ActiveImports { get; init; } = [];
}
