using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using System.Security.Cryptography;

namespace IntoChat.Invocation;

public static class BrainBlobSealer
{
    public static byte[] Seal(
        BrainId senderBrain,
        BrainKeyPair senderKeys,
        ReadOnlySpan<byte> plaintext,
        IReadOnlyList<(BrainId BrainId, BrainPublicKeys PublicKeys)> recipients)
    {
        ArgumentNullException.ThrowIfNull(senderKeys);
        var (headerBeforeSig, ciphertext) = BrainBlobCodec.PrepareSealedBlob(senderBrain, plaintext, recipients);
        var signature = senderKeys.SigningKey.SignData(headerBeforeSig, HashAlgorithmName.SHA256);
        return BrainBlobCodec.AssembleContainer(headerBeforeSig, signature, ciphertext);
    }

    public static async ValueTask<byte[]> SealAsync(
        BrainId senderBrain,
        IBrainKeySigner senderSigner,
        ReadOnlyMemory<byte> plaintext,
        IReadOnlyList<(BrainId BrainId, BrainPublicKeys PublicKeys)> recipients,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(senderSigner);
        var (headerBeforeSig, ciphertext) = BrainBlobCodec.PrepareSealedBlob(senderBrain, plaintext.Span, recipients);
        var signature = await senderSigner.SignDataAsync(senderBrain, headerBeforeSig, ct).ConfigureAwait(false);
        return BrainBlobCodec.AssembleContainer(headerBeforeSig, signature, ciphertext);
    }

    public static byte[] Unseal(
        ReadOnlySpan<byte> sealedBlob,
        BrainId recipientBrain,
        BrainKeyPair recipientKeys,
        BrainPublicKeys expectedSenderPublicKeys)
    {
        ArgumentNullException.ThrowIfNull(recipientKeys);
        ArgumentNullException.ThrowIfNull(expectedSenderPublicKeys);

        var parsed = BrainBlobCodec.ParseAndVerify(sealedBlob, recipientBrain, expectedSenderPublicKeys);
        byte[]? sharedSecret = null;
        try
        {
            sharedSecret = EciesP256Sealer.DeriveSharedSecret(recipientKeys, parsed.RecipientEntry.EphemeralPublicKeySpki);
            return BrainBlobCodec.UnwrapAndDecrypt(parsed, recipientBrain, sharedSecret);
        }
        finally
        {
            if (sharedSecret is not null) { CryptographicOperations.ZeroMemory(sharedSecret); }
        }
    }

    public static async ValueTask<byte[]> UnsealAsync(
        ReadOnlyMemory<byte> sealedBlob,
        BrainId recipientBrain,
        IBrainKeySigner recipientSigner,
        BrainPublicKeys expectedSenderPublicKeys,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(recipientSigner);
        ArgumentNullException.ThrowIfNull(expectedSenderPublicKeys);

        var parsed = BrainBlobCodec.ParseAndVerify(sealedBlob.Span, recipientBrain, expectedSenderPublicKeys);
        byte[]? sharedSecret = null;
        try
        {
            sharedSecret = await recipientSigner
                .DeriveSharedSecretAsync(recipientBrain, parsed.RecipientEntry.EphemeralPublicKeySpki, ct)
                .ConfigureAwait(false);
            return BrainBlobCodec.UnwrapAndDecrypt(parsed, recipientBrain, sharedSecret);
        }
        finally
        {
            if (sharedSecret is not null) { CryptographicOperations.ZeroMemory(sharedSecret); }
        }
    }
}
