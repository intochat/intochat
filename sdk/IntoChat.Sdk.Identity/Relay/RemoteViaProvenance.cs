using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;

namespace IntoChat.Sdk.Identity.Relay;

public sealed record RemoteViaProvenance(
    NeuronId Via,
    BrainId SenderBrain,
    NeuronId Target,
    string CallerAccount,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    byte[] Signature);

public static class RemoteViaProvenanceSigner
{
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromMinutes(10);

    private static ReadOnlySpan<byte> DomainSeparator => "DigitalBrain.RemoteViaProvenance.v1"u8;

    public static RemoteViaProvenance Sign(
        NeuronId via,
        BrainId senderBrain,
        NeuronId target,
        string callerAccount,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        BrainKeyPair keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ValidateSignArgs(via, senderBrain, callerAccount, issuedAtUtc, expiresAtUtc);
        var canonical = BuildCanonicalBytes(via, senderBrain, target, callerAccount, issuedAtUtc, expiresAtUtc);
        var signature = keys.SigningKey.SignData(canonical, HashAlgorithmName.SHA256);
        return new RemoteViaProvenance(via, senderBrain, target, callerAccount, issuedAtUtc.ToUniversalTime(), expiresAtUtc.ToUniversalTime(), signature);
    }

    public static async ValueTask<RemoteViaProvenance> SignAsync(
        NeuronId via,
        BrainId senderBrain,
        NeuronId target,
        string callerAccount,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        IBrainKeySigner signer,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signer);
        ValidateSignArgs(via, senderBrain, callerAccount, issuedAtUtc, expiresAtUtc);
        var canonical = BuildCanonicalBytes(via, senderBrain, target, callerAccount, issuedAtUtc, expiresAtUtc);
        var signature = await signer.SignDataAsync(senderBrain, canonical, ct).ConfigureAwait(false);
        return new RemoteViaProvenance(via, senderBrain, target, callerAccount, issuedAtUtc.ToUniversalTime(), expiresAtUtc.ToUniversalTime(), signature);
    }

    public static bool Verify(
        RemoteViaProvenance? provenance, BrainId expectedSenderBrain, NeuronId expectedTarget,
        string expectedCallerAccount, BrainPublicKeys expectedSenderPublicKeys, DateTimeOffset nowUtc, TimeSpan maxClockSkew)
    {
        if (!HasValidEnvelopeShape(provenance, expectedSenderBrain, expectedTarget, expectedCallerAccount, expectedSenderPublicKeys)) { return false; }
        var issued = provenance!.IssuedAtUtc.ToUniversalTime();
        var expires = provenance.ExpiresAtUtc.ToUniversalTime();
        var now = nowUtc.ToUniversalTime();
        var lifetime = expires - issued;
        if (lifetime <= TimeSpan.Zero || lifetime > MaxLifetime || expires <= now || issued > now + maxClockSkew) { return false; }
        try
        {
            BrainPublicKeyValidation.ValidateNistP256SigningKey(expectedSenderPublicKeys.SigningKey);
            var canonical = BuildCanonicalBytes(provenance.Via, provenance.SenderBrain, provenance.Target, provenance.CallerAccount, issued, expires);
            using var verifier = ECDsa.Create();
            verifier.ImportSubjectPublicKeyInfo(expectedSenderPublicKeys.SigningKey, out _);
            return verifier.VerifyData(canonical, provenance.Signature, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException) { return false; }
    }

    private static bool HasValidEnvelopeShape(
        RemoteViaProvenance? provenance, BrainId expectedSenderBrain, NeuronId expectedTarget, string expectedCallerAccount, BrainPublicKeys expectedSenderPublicKeys)
        => provenance is not null && expectedSenderPublicKeys is not null
           && !string.IsNullOrWhiteSpace(expectedSenderBrain.Value) && !string.IsNullOrWhiteSpace(expectedCallerAccount)
           && provenance.SenderBrain == expectedSenderBrain && provenance.Via.Brain == expectedSenderBrain
           && !string.IsNullOrWhiteSpace(provenance.Via.Type) && !string.IsNullOrWhiteSpace(provenance.Via.Key)
           && provenance.Target == expectedTarget && string.Equals(provenance.CallerAccount, expectedCallerAccount, StringComparison.Ordinal)
           && provenance.Signature is { Length: > 0 };

    private static void ValidateSignArgs(
        NeuronId via,
        BrainId senderBrain,
        string callerAccount,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        if (via.Brain != senderBrain)
        {
            throw new UnauthorizedAccessException($"Cannot attest Via neuron '{via}' outside sender brain '{senderBrain.Value}'.");
        }

        if (string.IsNullOrWhiteSpace(via.Type) || string.IsNullOrWhiteSpace(via.Key))
        {
            throw new ArgumentException("Via neuron must have a non-empty type and key.", nameof(via));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(callerAccount);

        var lifetime = expiresAtUtc - issuedAtUtc;
        if (lifetime <= TimeSpan.Zero || lifetime > MaxLifetime)
        {
            throw new ArgumentOutOfRangeException(nameof(expiresAtUtc), $"Via provenance lifetime must be between 1 tick and {MaxLifetime}.");
        }
    }

    private static byte[] BuildCanonicalBytes(
        NeuronId via, BrainId senderBrain, NeuronId target, string callerAccount, DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc)
    {
        var viaBytes = Encoding.UTF8.GetBytes(via.ToString());
        var senderBytes = Encoding.UTF8.GetBytes(senderBrain.Value ?? string.Empty);
        var targetBytes = Encoding.UTF8.GetBytes(target.ToString());
        var accountBytes = Encoding.UTF8.GetBytes(callerAccount);
        var total = 4 + DomainSeparator.Length + 4 + viaBytes.Length + 4 + senderBytes.Length + 4 + targetBytes.Length + 4 + accountBytes.Length + 16;
        var buffer = new byte[total];
        var offset = 0;
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, DomainSeparator);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, viaBytes);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, senderBytes);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, targetBytes);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, accountBytes);
        BinaryPrimitives.WriteInt64BigEndian(buffer.AsSpan(offset, 8), issuedAtUtc.ToUniversalTime().ToUnixTimeMilliseconds());
        offset += 8;
        BinaryPrimitives.WriteInt64BigEndian(buffer.AsSpan(offset, 8), expiresAtUtc.ToUniversalTime().ToUnixTimeMilliseconds());
        return buffer;
    }
}
