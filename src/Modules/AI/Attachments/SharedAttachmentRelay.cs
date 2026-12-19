using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Invocation;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Attachments;

internal sealed class SharedAttachmentRelay(IServiceProvider services)
{
    private IBrainRelayClient? TryGetRelayClient()
        => services.GetService<IBrainRelayClientProvider>()?.TryGetClient()
            ?? services.GetService<IBrainRelayClient>();

    public bool IsAvailable
        => TryGetRelayClient() is not null && services.GetService<IBrainKeySigner>() is not null;

    public async Task<AttachmentRef> SealAndUploadAsync(
        BrainId senderBrain,
        AttachmentRef localAttachment,
        IReadOnlyList<(BrainId BrainId, BrainPublicKeys PublicKeys)> recipients,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(localAttachment);
        ArgumentNullException.ThrowIfNull(recipients);
        var (store, relay, signer) = ResolveRequiredServices();

        var stored = await store.TryReadAsync(senderBrain, localAttachment.Id, ct).ConfigureAwait(false)
            ?? throw new UnauthorizedAccessException($"Attachment '{localAttachment.Id}' is not accessible from brain '{senderBrain.Value}'.");
        if (recipients.Count == 0 || recipients.Count > BrainBlobLimits.MaxRecipients)
        {
            throw new ArgumentOutOfRangeException(nameof(recipients), recipients.Count, $"Shared attachment relay requires between 1 and {BrainBlobLimits.MaxRecipients} recipients.");
        }

        var recipientBrainIds = new BrainId[recipients.Count];
        for (var i = 0; i < recipients.Count; i++) { BrainPublicKeyValidation.ValidateNistP256(recipients[i].PublicKeys); recipientBrainIds[i] = recipients[i].BrainId; }

        var sealedBytes = await BrainBlobSealer.SealAsync(senderBrain, signer, stored.Bytes, recipients, ct).ConfigureAwait(false);
        var uploaded = await relay.UploadBlobAsync(sealedBytes, recipientBrainIds, ct).ConfigureAwait(false);
        return localAttachment with
        { SizeBytes = stored.Metadata.SizeBytes, Sha256 = stored.Metadata.Sha256, BlobId = uploaded.BlobId, BlobSha256 = uploaded.Sha256, SenderBrainId = senderBrain.Value };
    }

    public async Task<(AttachmentRef Attachment, byte[] Plaintext)> DownloadAndUnsealAsync(
        BrainId recipientBrain,
        AttachmentRef remoteAttachment,
        BrainPublicKeys? expectedSenderKeys = null,
        string? redactedTranscript = null,
        bool persistToLocalStore = true,
        ConversationId? conversationId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(remoteAttachment);
        if (!BrainBlobLimits.IsValidBlobId(remoteAttachment.BlobId)
            || !FriendCodeBundleSigner.IsLowercaseSha256Hex(remoteAttachment.BlobSha256)
            || string.IsNullOrWhiteSpace(remoteAttachment.SenderBrainId))
        {
            throw new UnauthorizedAccessException("Shared attachment is missing verified E2EE blob metadata.");
        }

        var (_, relay, signer) = ResolveRequiredServices();
        var senderBrain = new BrainId(remoteAttachment.SenderBrainId.Trim());
        var senderKeys = await ResolveSenderKeysAsync(recipientBrain, senderBrain, expectedSenderKeys, signer, ct).ConfigureAwait(false);

        var downloaded = await relay.DownloadBlobAsync(remoteAttachment.BlobId!, remoteAttachment.BlobSha256, ct).ConfigureAwait(false)
            ?? throw new UnauthorizedAccessException($"Shared E2EE blob '{remoteAttachment.BlobId}' was not found or is unauthorized.");

        var plaintext = await BrainBlobSealer.UnsealAsync(downloaded.Ciphertext, recipientBrain, signer, senderKeys, ct).ConfigureAwait(false);
        var validated = AttachmentValidator.ValidateUpload(
            remoteAttachment.FileName,
            remoteAttachment.MediaType,
            plaintext,
            string.Equals(remoteAttachment.Kind, AttachmentValidator.KindVoiceNote, StringComparison.Ordinal),
            remoteAttachment.DurationMs);

        if (!string.IsNullOrWhiteSpace(remoteAttachment.Sha256) && !string.Equals(validated.Sha256, remoteAttachment.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new CryptographicException("Decrypted shared attachment SHA-256 digest does not match envelope metadata.");
        }

        return await MaterializeResultAsync(recipientBrain, senderBrain, remoteAttachment, validated, plaintext, downloaded.Sha256, redactedTranscript, persistToLocalStore, conversationId, ct).ConfigureAwait(false);
    }

    private (FileAttachmentStore Store, IBrainRelayClient Relay, IBrainKeySigner Signer) ResolveRequiredServices()
    {
        var store = services.GetService<FileAttachmentStore>() ?? throw new InvalidOperationException("Attachment store is unavailable; cannot seal attachment.");
        var relay = TryGetRelayClient() ?? throw new InvalidOperationException("Brain relay client is not configured; cannot access shared E2EE blob.");
        var signer = services.GetService<IBrainKeySigner>() ?? throw new InvalidOperationException("Brain key signer is unavailable; cannot process shared E2EE blob.");
        return (store, relay, signer);
    }

    private async Task<BrainPublicKeys> ResolveSenderKeysAsync(
        BrainId recipientBrain,
        BrainId senderBrain,
        BrainPublicKeys? expectedSenderKeys,
        IBrainKeySigner signer,
        CancellationToken ct)
    {
        var keys = expectedSenderKeys;
        if (keys is null)
        {
            if (senderBrain == recipientBrain) { keys = await signer.GetPublicKeysAsync(recipientBrain, ct).ConfigureAwait(false); }
            else if (services.GetService<IBrainKeyDirectory>() is { } dir) { keys = await dir.GetPinnedKeysForAsync(recipientBrain, senderBrain, ct).ConfigureAwait(false); }
        }
        if (keys is null) { throw new CryptographicException($"No pinned public keys are known for blob sender brain '{senderBrain.Value}'."); }
        BrainPublicKeyValidation.ValidateNistP256(keys);
        return keys;
    }

    private async Task<(AttachmentRef, byte[])> MaterializeResultAsync(
        BrainId recipientBrain,
        BrainId senderBrain,
        AttachmentRef remoteAttachment,
        ValidatedAttachment validated,
        byte[] plaintext,
        string blobSha256,
        string? redactedTranscript,
        bool persistToLocalStore,
        ConversationId? conversationId,
        CancellationToken ct)
    {
        if (persistToLocalStore && services.GetService<FileAttachmentStore>() is { } store)
        {
            var saved = await store.SaveAsync(recipientBrain, conversationId, validated, plaintext, redactedTranscript, ct).ConfigureAwait(false);
            return (saved with { BlobId = remoteAttachment.BlobId, BlobSha256 = blobSha256, SenderBrainId = senderBrain.Value }, plaintext);
        }

        var materialized = remoteAttachment with
        {
            Kind = validated.Kind,
            FileName = validated.FileName,
            MediaType = validated.MediaType,
            SizeBytes = validated.SizeBytes,
            Sha256 = validated.Sha256,
            DurationMs = validated.DurationMs,
            Transcript = redactedTranscript,
            BlobSha256 = blobSha256,
            SenderBrainId = senderBrain.Value,
        };
        return (materialized, plaintext);
    }
}
