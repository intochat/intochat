using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Invocation;

namespace DigitalBrain.Capabilities.Mesh;

public enum CapabilityGrantFailure
{
    None = 0,
    MalformedGrant,
    UntrustedIssuer,
    InvalidSignature,
    PeerCertificateMismatch,
    Expired,
    RevokedEpoch,
    ScopeDenied,
    RateLimited,
    StorageQuotaExceeded,
}

public readonly record struct CapabilityGrantDecision(bool Allowed, CapabilityGrantFailure Failure = CapabilityGrantFailure.None)
{
    public static CapabilityGrantDecision Allow() => new(true, CapabilityGrantFailure.None);
    public static CapabilityGrantDecision Deny(CapabilityGrantFailure failure) => new(false, failure);
}

/// <summary>
/// Mints and verifies stateless NIST P-256 ECDSA <see cref="PeerCapabilityGrant"/> tokens, binding every request
/// to the authenticated mTLS client certificate SPKI, allowed scopes, expiry, revocation epoch, rate limit, and byte quota.
/// </summary>
public sealed class CapabilityGrantVerifier
{
    private const string DomainPrefix = "digitalbrain-mesh-grant-v1\n";

    private readonly TimeProvider _clock;
    private readonly Func<string, ReadOnlyMemory<byte>, bool>? _issuerTrustPredicate;
    private readonly Func<string, long>? _minimumRevocationEpochLookup;
    private readonly ConcurrentDictionary<(string GrantId, long MinuteBucket), int> _rateWindows = new();

    public CapabilityGrantVerifier(
        TimeProvider? clock = null,
        Func<string, ReadOnlyMemory<byte>, bool>? issuerTrustPredicate = null,
        Func<string, long>? minimumRevocationEpochLookup = null)
    {
        _clock = clock ?? TimeProvider.System;
        _issuerTrustPredicate = issuerTrustPredicate;
        _minimumRevocationEpochLookup = minimumRevocationEpochLookup;
    }

    public static PeerCapabilityGrant MintGrant(
        string grantId,
        BrainId issuerBrainId,
        ECDsa issuerSigningKey,
        string subjectPeerId,
        ReadOnlySpan<byte> subjectPublicKeySpki,
        IReadOnlyList<string> allowedScopes,
        long maxStorageBytes,
        int maxRequestsPerMinute,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        long revocationEpoch = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantId);
        ArgumentNullException.ThrowIfNull(issuerSigningKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectPeerId);
        ArgumentNullException.ThrowIfNull(allowedScopes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxStorageBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRequestsPerMinute);
        ArgumentOutOfRangeException.ThrowIfNegative(revocationEpoch);
        if (expiresAtUtc <= issuedAtUtc)
        {
            throw new ArgumentException("Grant expiration must be strictly after issuance.", nameof(expiresAtUtc));
        }

        var issuerSpki = issuerSigningKey.ExportSubjectPublicKeyInfo();
        BrainPublicKeyValidation.ValidateNistP256SigningKey(issuerSpki);
        BrainPublicKeyValidation.ValidateNistP256SigningKey(subjectPublicKeySpki);

        var scopes = allowedScopes.Where(static s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (scopes.Length == 0)
        {
            throw new ArgumentException("At least one capability scope is required.", nameof(allowedScopes));
        }

        var subjectSpkiArray = subjectPublicKeySpki.ToArray();
        var canonical = BuildCanonicalBytes(
            grantId,
            issuerBrainId.Value,
            issuerSpki,
            subjectPeerId,
            subjectSpkiArray,
            scopes,
            maxStorageBytes,
            maxRequestsPerMinute,
            issuedAtUtc,
            expiresAtUtc,
            revocationEpoch);
        var signature = issuerSigningKey.SignData(canonical, HashAlgorithmName.SHA256);

        return new PeerCapabilityGrant(
            grantId,
            issuerBrainId.Value,
            issuerSpki,
            subjectPeerId,
            subjectSpkiArray,
            scopes,
            maxStorageBytes,
            maxRequestsPerMinute,
            issuedAtUtc,
            expiresAtUtc,
            revocationEpoch,
            signature);
    }

    public static async ValueTask<PeerCapabilityGrant> MintGrantAsync(
        string grantId,
        BrainId issuerBrainId,
        IBrainKeySigner issuerSigner,
        string subjectPeerId,
        byte[] subjectPublicKeySpki,
        IReadOnlyList<string> allowedScopes,
        long maxStorageBytes,
        int maxRequestsPerMinute,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        long revocationEpoch = 0,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantId);
        ArgumentNullException.ThrowIfNull(issuerSigner);
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectPeerId);
        ArgumentNullException.ThrowIfNull(subjectPublicKeySpki);
        ArgumentNullException.ThrowIfNull(allowedScopes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxStorageBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRequestsPerMinute);
        ArgumentOutOfRangeException.ThrowIfNegative(revocationEpoch);
        if (expiresAtUtc <= issuedAtUtc)
        {
            throw new ArgumentException("Grant expiration must be strictly after issuance.", nameof(expiresAtUtc));
        }

        var issuerKeys = await issuerSigner.GetPublicKeysAsync(issuerBrainId, ct).ConfigureAwait(false);
        BrainPublicKeyValidation.ValidateNistP256SigningKey(issuerKeys.SigningKey);
        BrainPublicKeyValidation.ValidateNistP256SigningKey(subjectPublicKeySpki);

        var scopes = allowedScopes.Where(static s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (scopes.Length == 0)
        {
            throw new ArgumentException("At least one capability scope is required.", nameof(allowedScopes));
        }

        var canonical = BuildCanonicalBytes(
            grantId,
            issuerBrainId.Value,
            issuerKeys.SigningKey,
            subjectPeerId,
            subjectPublicKeySpki,
            scopes,
            maxStorageBytes,
            maxRequestsPerMinute,
            issuedAtUtc,
            expiresAtUtc,
            revocationEpoch);
        var signature = await issuerSigner.SignDataAsync(issuerBrainId, canonical, ct).ConfigureAwait(false);

        return new PeerCapabilityGrant(
            grantId,
            issuerBrainId.Value,
            issuerKeys.SigningKey,
            subjectPeerId,
            (byte[])subjectPublicKeySpki.Clone(),
            scopes,
            maxStorageBytes,
            maxRequestsPerMinute,
            issuedAtUtc,
            expiresAtUtc,
            revocationEpoch,
            signature);
    }

    public CapabilityGrantDecision Verify(
        PeerCapabilityGrant? grant,
        ReadOnlySpan<byte> authenticatedPeerSpki,
        string requiredScope,
        long projectedStorageBytes = 0,
        bool consumeRateBudget = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredScope);

        if (grant is null
            || string.IsNullOrWhiteSpace(grant.GrantId)
            || !BrainId.IsValid(grant.IssuerBrainId)
            || string.IsNullOrWhiteSpace(grant.SubjectPeerId)
            || grant.IssuerPublicKeySpki is null
            || grant.SubjectPublicKeySpki is null
            || grant.AllowedScopes is null
            || grant.IssuerSignature is null
            || grant.MaxStorageBytes < 0
            || grant.MaxRequestsPerMinute <= 0
            || grant.RevocationEpoch < 0)
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.MalformedGrant);
        }

        try
        {
            BrainPublicKeyValidation.ValidateNistP256SigningKey(grant.IssuerPublicKeySpki);
            BrainPublicKeyValidation.ValidateNistP256SigningKey(grant.SubjectPublicKeySpki);
        }
        catch (CryptographicException)
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.MalformedGrant);
        }

        // Gate 2 + Gate 3 binding: caller's mTLS certificate SPKI MUST match either SubjectPublicKeySpki (friend invoking host)
        // or IssuerPublicKeySpki (brain owner pushing/pulling their own shards to a host peer that granted/accepted this token).
        if (authenticatedPeerSpki.IsEmpty
            || (!CryptographicOperations.FixedTimeEquals(authenticatedPeerSpki, grant.SubjectPublicKeySpki)
                && !CryptographicOperations.FixedTimeEquals(authenticatedPeerSpki, grant.IssuerPublicKeySpki)))
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.PeerCertificateMismatch);
        }

        if (_issuerTrustPredicate is not null && !_issuerTrustPredicate(grant.IssuerBrainId, grant.IssuerPublicKeySpki))
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.UntrustedIssuer);
        }

        if (!VerifySignature(grant))
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.InvalidSignature);
        }

        var now = _clock.GetUtcNow();
        if (now >= grant.ExpiresAtUtc)
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.Expired);
        }

        if (_minimumRevocationEpochLookup is not null && grant.RevocationEpoch < _minimumRevocationEpochLookup(grant.IssuerBrainId))
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.RevokedEpoch);
        }

        if (!ScopeSatisfied(grant.AllowedScopes, requiredScope))
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.ScopeDenied);
        }

        if (projectedStorageBytes > grant.MaxStorageBytes)
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.StorageQuotaExceeded);
        }

        if (consumeRateBudget)
        {
            var bucket = now.ToUnixTimeSeconds() / 60;
            PruneStaleBuckets(bucket);
            var count = _rateWindows.AddOrUpdate((grant.GrantId, bucket), 1, static (_, existing) => existing + 1);
            if (count > grant.MaxRequestsPerMinute)
            {
                return CapabilityGrantDecision.Deny(CapabilityGrantFailure.RateLimited);
            }
        }

        return CapabilityGrantDecision.Allow();
    }

    private static bool ScopeSatisfied(string[] allowedScopes, string requiredScope)
    {
        if (allowedScopes.Contains(requiredScope, StringComparer.Ordinal))
        {
            return true;
        }

        // mesh.shard.rw implies mesh.shard.read.
        return string.Equals(requiredScope, MeshScopes.ShardRead, StringComparison.Ordinal)
            && allowedScopes.Contains(MeshScopes.ShardReadWrite, StringComparer.Ordinal);
    }

    private static bool VerifySignature(PeerCapabilityGrant grant)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(grant.IssuerPublicKeySpki, out _);
            var canonical = BuildCanonicalBytes(
                grant.GrantId,
                grant.IssuerBrainId,
                grant.IssuerPublicKeySpki,
                grant.SubjectPeerId,
                grant.SubjectPublicKeySpki,
                grant.AllowedScopes,
                grant.MaxStorageBytes,
                grant.MaxRequestsPerMinute,
                grant.IssuedAtUtc,
                grant.ExpiresAtUtc,
                grant.RevocationEpoch);
            return ecdsa.VerifyData(canonical, grant.IssuerSignature, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private void PruneStaleBuckets(long currentBucket)
    {
        if (_rateWindows.Count < 256)
        {
            return;
        }

        foreach (var key in _rateWindows.Keys)
        {
            if (key.MinuteBucket < currentBucket - 1)
            {
                _rateWindows.TryRemove(key, out _);
            }
        }
    }

    private static byte[] BuildCanonicalBytes(
        string grantId,
        string issuerBrainId,
        byte[] issuerSpki,
        string subjectPeerId,
        byte[] subjectSpki,
        string[] scopes,
        long maxStorageBytes,
        int maxRequestsPerMinute,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc,
        long revocationEpoch)
    {
        var sb = new StringBuilder();
        sb.Append(DomainPrefix);
        sb.Append(grantId).Append('\n');
        sb.Append(issuerBrainId).Append('\n');
        sb.Append(Convert.ToBase64String(issuerSpki)).Append('\n');
        sb.Append(subjectPeerId).Append('\n');
        sb.Append(Convert.ToBase64String(subjectSpki)).Append('\n');
        sb.Append(string.Join(',', scopes)).Append('\n');
        sb.Append(maxStorageBytes).Append('\n');
        sb.Append(maxRequestsPerMinute).Append('\n');
        sb.Append(issuedAtUtc.ToUnixTimeMilliseconds()).Append('\n');
        sb.Append(expiresAtUtc.ToUnixTimeMilliseconds()).Append('\n');
        sb.Append(revocationEpoch).Append('\n');
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}
