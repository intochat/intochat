using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Sdk.Identity.Mesh;

internal static class CapabilityGrantCodec
{
    private static ReadOnlySpan<byte> DomainPrefix => "digitalbrain-mesh-grant-v1\n"u8;

    public static (string[] Scopes, byte[] SubjectSpki, byte[] Canonical) PrepareMint(
        string grantId, BrainId issuerBrainId, byte[] issuerSpki, string subjectPeerId, ReadOnlySpan<byte> subjectPublicKeySpki,
        IReadOnlyList<string> allowedScopes, long maxStorageBytes, int maxRequestsPerMinute,
        DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc, long revocationEpoch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectPeerId);
        ArgumentNullException.ThrowIfNull(allowedScopes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxStorageBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRequestsPerMinute);
        ArgumentOutOfRangeException.ThrowIfNegative(revocationEpoch);
        if (expiresAtUtc <= issuedAtUtc) { throw new ArgumentException("Grant expiration must be strictly after issuance.", nameof(expiresAtUtc)); }
        BrainPublicKeyValidation.ValidateNistP256SigningKey(issuerSpki);
        BrainPublicKeyValidation.ValidateNistP256SigningKey(subjectPublicKeySpki);
        var scopes = allowedScopes.Where(static s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (scopes.Length == 0) { throw new ArgumentException("At least one capability scope is required.", nameof(allowedScopes)); }
        var subjectSpkiArray = subjectPublicKeySpki.ToArray();
        var canonical = BuildCanonicalBytes(grantId, issuerBrainId.Value, issuerSpki, subjectPeerId, subjectSpkiArray, scopes, maxStorageBytes, maxRequestsPerMinute, issuedAtUtc, expiresAtUtc, revocationEpoch);
        return (scopes, subjectSpkiArray, canonical);
    }

    public static bool HasValidShapeAndKeys(PeerCapabilityGrant? grant)
    {
        if (grant is null || string.IsNullOrWhiteSpace(grant.GrantId) || !BrainId.IsValid(grant.IssuerBrainId)
            || string.IsNullOrWhiteSpace(grant.SubjectPeerId) || grant.IssuerPublicKeySpki is null || grant.SubjectPublicKeySpki is null
            || grant.AllowedScopes is null || grant.IssuerSignature is null || grant.MaxStorageBytes < 0
            || grant.MaxRequestsPerMinute <= 0 || grant.RevocationEpoch < 0)
        {
            return false;
        }
        try
        {
            BrainPublicKeyValidation.ValidateNistP256SigningKey(grant.IssuerPublicKeySpki);
            BrainPublicKeyValidation.ValidateNistP256SigningKey(grant.SubjectPublicKeySpki);
            return true;
        }
        catch (CryptographicException) { return false; }
    }

    public static bool VerifySignature(PeerCapabilityGrant grant)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(grant.IssuerPublicKeySpki, out _);
            var canonical = BuildCanonicalBytes(grant.GrantId, grant.IssuerBrainId, grant.IssuerPublicKeySpki, grant.SubjectPeerId,
                grant.SubjectPublicKeySpki, grant.AllowedScopes, grant.MaxStorageBytes, grant.MaxRequestsPerMinute,
                grant.IssuedAtUtc, grant.ExpiresAtUtc, grant.RevocationEpoch);
            return ecdsa.VerifyData(canonical, grant.IssuerSignature, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException) { return false; }
    }

    public static byte[] BuildCanonicalBytes(
        string grantId, string issuerBrainId, byte[] issuerSpki, string subjectPeerId, byte[] subjectSpki,
        string[] scopes, long maxStorageBytes, int maxRequestsPerMinute, DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc, long revocationEpoch)
    {
        var writer = new ArrayBufferWriter<byte>(512);
        writer.Write(DomainPrefix);
        WriteLineUtf8(writer, grantId);
        WriteLineUtf8(writer, issuerBrainId);
        WriteLineBase64(writer, issuerSpki);
        WriteLineUtf8(writer, subjectPeerId);
        WriteLineBase64(writer, subjectSpki);
        WriteLineUtf8(writer, string.Join(',', scopes));
        WriteLineInt64(writer, maxStorageBytes);
        WriteLineInt64(writer, maxRequestsPerMinute);
        WriteLineInt64(writer, issuedAtUtc.ToUnixTimeMilliseconds());
        WriteLineInt64(writer, expiresAtUtc.ToUnixTimeMilliseconds());
        WriteLineInt64(writer, revocationEpoch);
        return writer.WrittenSpan.ToArray();
    }

    private static void WriteLineUtf8(ArrayBufferWriter<byte> writer, string value)
    {
        var len = Encoding.UTF8.GetByteCount(value);
        var span = writer.GetSpan(len + 1);
        Encoding.UTF8.GetBytes(value, span);
        span[len] = (byte)'\n';
        writer.Advance(len + 1);
    }

    private static void WriteLineBase64(ArrayBufferWriter<byte> writer, ReadOnlySpan<byte> data)
    {
        var maxLen = Base64.GetMaxEncodedToUtf8Length(data.Length);
        var span = writer.GetSpan(maxLen + 1);
        Base64.EncodeToUtf8(data, span, out _, out var written);
        span[written] = (byte)'\n';
        writer.Advance(written + 1);
    }

    private static void WriteLineInt64(ArrayBufferWriter<byte> writer, long value)
    {
        var span = writer.GetSpan(32);
        Utf8Formatter.TryFormat(value, span, out var written);
        span[written] = (byte)'\n';
        writer.Advance(written + 1);
    }
}
