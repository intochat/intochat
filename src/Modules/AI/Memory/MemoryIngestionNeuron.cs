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
/// directly when a user posts them in an owner-trusted conversation, or when <see cref="AttachmentStored"/> is published.
/// Replaces the fragile out-of-process <c>ino-memory-import.cs</c> sandbox behavior hop so production imports never fail
/// on sandbox cold-starts, missing <c>IRelateGraph</c> script grants, or 2-second conversation watchdog fallbacks.
/// </summary>
[Neuron(NeuronType, State = "memory-ingestion")]
[Reacts(typeof(IConversation), typeof(UserMessagePosted))]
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

            await IngestAttachmentOnceAsync(attachment.Id, attachment.FileName, conversationKey).ConfigureAwait(true);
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
        return IngestAttachmentAsync(stored.AttachmentId, stored.FileName, conversationKey, allowRetry: true);
    }

    private Task IngestAttachmentOnceAsync(string attachmentId, string fileName, string conversationKey)
        => IngestAttachmentAsync(attachmentId, fileName, conversationKey, allowRetry: false);

    private async Task IngestAttachmentAsync(string attachmentId, string fileName, string conversationKey, bool allowRetry)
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
        await Store(State with
        {
            Revision = State.Revision + 1,
            ProcessedAttachmentIds = nextProcessed,
        }).ConfigureAwait(true);

        try
        {
            using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
            var importers = Brain.Get<ISqliteImporters>();
            var chat = Brain.Get<IConversation>(conversationKey);
            var match = await importers.Recognize(cleanId).ConfigureAwait(true);
            await chat.PostReply("ino", match.Explain(fileName)).ConfigureAwait(true);
            if (!match.Matched)
            {
                return;
            }

            await importers.Import(cleanId, fileName, match.ImporterId!, conversationKey, OwnerId).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogSwallowed(ex, $"MemoryIngestionNeuron failed importing SQLite attachment '{cleanId}' ({fileName}).");
        }
    }
}

public sealed record MemoryIngestionState
{
    public long Revision { get; init; }
    public string[] ProcessedAttachmentIds { get; init; } = [];
}
