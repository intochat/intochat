using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

// The conversation's attachments: stored ones checked against this brain, a host's sealed end to end for a shared thread's
// members, and a friend's relay blobs verified against the sender brain's pinned keys. Owned by the conversation; it holds no state.
internal sealed partial class SharedThreadAttachments(
    IServiceProvider services,
    INeuronContext context,
    NeuronId thread,
    ConversationId conversation,
    Func<string, Task<string>> mask,
    Func<IDisposable?> ownModuleIfForeign,
    ILogger logger)
{
    public async Task<AttachmentRef[]> Sanitize(AttachmentRef[] attachments)
    {
        var store = services.GetService<FileAttachmentStore>()
            ?? throw new InvalidOperationException("Attachment store is unavailable; attachments cannot be verified.");

        var result = new AttachmentRef[attachments.Length];
        long totalStoredBytes = 0;
        for (var i = 0; i < attachments.Length; i++)
        {
            var item = attachments[i];
            var meta = await store.TryReadMetadataAsync(thread.Brain, item.Id, CancellationToken.None)
                ?? throw new UnauthorizedAccessException($"Attachment '{item.Id}' is not accessible from this brain.");

            var descriptor = new AttachmentValidator.AttachmentDescriptor(meta.Kind, meta.MediaType, meta.SizeBytes);
            descriptor.EnsureValidStoredSize(meta.Id);

            totalStoredBytes += meta.SizeBytes;
            if (totalStoredBytes > AttachmentValidator.MaxTotalTurnAttachmentBytes)
            {
                throw new ArgumentException(
                    $"Combined stored attachments exceed the {AttachmentValidator.MaxTotalTurnAttachmentBytes / (1024 * 1024)} MiB per-turn limit.",
                    nameof(attachments));
            }

            var maskedTranscript = string.IsNullOrWhiteSpace(meta.Transcript)
                ? null
                : await mask(meta.Transcript);

            result[i] = new AttachmentRef(
                Id: meta.Id,
                Kind: meta.Kind,
                FileName: AttachmentValidator.SanitizeFileName(meta.FileName),
                MediaType: AttachmentValidator.NormalizeMediaType(meta.MediaType),
                SizeBytes: meta.SizeBytes,
                Url: $"/ai/attachments/{meta.Id}",
                DurationMs: meta.DurationMs,
                Transcript: maskedTranscript,
                Sha256: meta.Sha256);
        }

        return result;
    }

    // The host's attachments are sealed for itself and every member brain; with no relay or signer they stay local.
    public async Task<AttachmentRef[]> SealForMembers(AttachmentRef[] attachments, SeatedMember[] members)
    {
        var sanitized = await Sanitize(attachments);
        if (members.Length == 0)
        {
            return sanitized;
        }

        var sharedRelay = services.GetService<SharedAttachmentRelay>();
        var signer = services.GetService<IBrainKeySigner>();
        if (sharedRelay is not { IsAvailable: true } || signer is null)
        {
            return sanitized;
        }

        var recipients = await Recipients(signer, members);
        if (recipients.Count == 0)
        {
            return sanitized;
        }

        var sealedRefs = new AttachmentRef[sanitized.Length];
        for (var i = 0; i < sanitized.Length; i++)
        {
            sealedRefs[i] = await sharedRelay.SealAndUploadAsync(thread.Brain, sanitized[i], recipients);
        }

        return sealedRefs;
    }

    // A friend may attach only relay blobs its own brain signed; each is unsealed into this brain's store.
    public async Task<AttachmentRef[]> ReceiveForeign(AttachmentRef[] attachments, BrainId senderBrain)
    {
        var sharedRelay = services.GetService<SharedAttachmentRelay>();
        if (sharedRelay is not { IsAvailable: true })
        {
            throw new UnauthorizedAccessException("Cross-brain friend messages cannot attach owner brain blobs directly.");
        }

        var senderKeys = await PeerKeys(senderBrain)
            ?? throw new UnauthorizedAccessException($"No pinned public keys are known for sender brain '{senderBrain.Value}'.");

        var materialized = new AttachmentRef[attachments.Length];
        for (var i = 0; i < attachments.Length; i++)
        {
            var item = attachments[i];
            if (string.IsNullOrWhiteSpace(item.BlobId)
                || string.IsNullOrWhiteSpace(item.BlobSha256)
                || !string.Equals(item.SenderBrainId, senderBrain.Value, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("Cross-brain friend messages must reference E2EE relay blobs signed by the sender brain.");
            }

            var maskedTranscript = string.IsNullOrWhiteSpace(item.Transcript)
                ? null
                : await mask(item.Transcript);

            var (saved, _) = await sharedRelay.DownloadAndUnsealAsync(
                thread.Brain,
                item,
                expectedSenderKeys: senderKeys,
                redactedTranscript: maskedTranscript,
                persistToLocalStore: true,
                conversationId: conversation);
            materialized[i] = saved;
        }

        return materialized;
    }

    private async Task<List<(BrainId BrainId, BrainPublicKeys PublicKeys)>> Recipients(IBrainKeySigner signer, SeatedMember[] members)
    {
        var result = new List<(BrainId BrainId, BrainPublicKeys PublicKeys)>(members.Length + 1);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var myKeys = await signer.GetPublicKeysAsync(thread.Brain);
        if (seen.Add(thread.Brain.Value))
        {
            result.Add((thread.Brain, myKeys));
        }

        foreach (var member in members)
        {
            if (string.IsNullOrWhiteSpace(member.Brain.Value) || !seen.Add(member.Brain.Value))
            {
                continue;
            }

            var memberKeys = await PeerKeys(member.Brain)
                ?? throw new UnauthorizedAccessException($"Cannot seal shared attachment: no pinned public keys for participant brain '{member.Brain.Value}'.");
            result.Add((member.Brain, memberKeys));
        }

        return result;
    }

    // Pinned keys come from the key directory first, then from the friend roster.
    private async Task<BrainPublicKeys?> PeerKeys(BrainId peerBrain)
    {
        if (services.GetService<IBrainKeyDirectory>() is { } directory)
        {
            using (ownModuleIfForeign())
            {
                if (await directory.GetPinnedKeysForAsync(thread.Brain, peerBrain) is { } pinned)
                {
                    return pinned;
                }
            }
        }

        try
        {
            using var module = ownModuleIfForeign();
            var friends = await context.Get<IFriends>(FriendsDefaults.Id(thread.Brain.Value)).List();
            return friends.FirstOrDefault(friend => friend.Brain == peerBrain)?.PublicKeys;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_resolving_peer_public_keys_from_frie(logger, error);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "resolving peer public keys from friend roster")]
    private static partial void Warn_resolving_peer_public_keys_from_frie(ILogger logger, Exception exception);
}
