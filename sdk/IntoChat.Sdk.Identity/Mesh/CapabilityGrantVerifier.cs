using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Sdk.Identity.Mesh;

public static class MeshScopes
{
    public const string ShardReadWrite = "mesh.shard.rw";
    public const string ShardRead = "mesh.shard.read";
    public const string EnvelopeRelay = "mesh.envelope.relay";
    public const string OwnerEdgeTunnel = "mesh.owner.edge";
}

public sealed record PeerCapabilityGrant(
    string GrantId,
    string IssuerBrainId,
    byte[] IssuerPublicKeySpki,
    string SubjectPeerId,
    byte[] SubjectPublicKeySpki,
    string[] AllowedScopes,
    long MaxStorageBytes,
    int MaxRequestsPerMinute,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    long RevocationEpoch,
    byte[] IssuerSignature);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PeerCapabilityGrant))]
public sealed partial class MeshGrantJsonContext : JsonSerializerContext;

public enum CapabilityGrantFailure
{
    None = 0,
    MalformedGrant,
    UntrustedIssuer,
    InvalidSignature,
    PeerCertificateMismatch,
    NotYetValid,
    Expired,
    RevokedEpoch,
    ScopeDenied,
    RateLimited,
    StorageQuotaExceeded,
}

public readonly record struct CapabilityGrantDecision(
    bool Allowed,
    CapabilityGrantFailure Failure = CapabilityGrantFailure.None)
{
    public static CapabilityGrantDecision Allow() => new(true, CapabilityGrantFailure.None);
    public static CapabilityGrantDecision Deny(CapabilityGrantFailure failure) => new(false, failure);
}

public interface ICapabilityGrantTrustPolicy
{
    bool IsTrustedGrantIssuer(string issuerBrainId, ReadOnlyMemory<byte> spki);
    long GetMinimumRevocationEpoch(string issuerBrainId);
}

public interface IAsyncCapabilityGrantTrustPolicy : ICapabilityGrantTrustPolicy
{
    Task EnsureHydratedAsync(string? brainId, CancellationToken ct = default);
}

public sealed class DenyAllCapabilityGrantTrustPolicy : ICapabilityGrantTrustPolicy
{
    public static DenyAllCapabilityGrantTrustPolicy Instance { get; } = new();

    private DenyAllCapabilityGrantTrustPolicy() { }

    public bool IsTrustedGrantIssuer(string issuerBrainId, ReadOnlyMemory<byte> spki) => false;
    public long GetMinimumRevocationEpoch(string issuerBrainId) => 0;
}

public sealed class AllowListedCapabilityGrantTrustPolicy : ICapabilityGrantTrustPolicy
{
    private readonly Dictionary<string, byte[]> _trustedIssuers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _minimumEpochs = new(StringComparer.Ordinal);

    public AllowListedCapabilityGrantTrustPolicy AddTrustedIssuer(string issuerBrainId, ReadOnlySpan<byte> spki, long minimumRevocationEpoch = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuerBrainId);
        if (spki.IsEmpty) { throw new ArgumentException("Issuer SPKI must not be empty.", nameof(spki)); }
        _trustedIssuers[issuerBrainId] = spki.ToArray();
        _minimumEpochs[issuerBrainId] = minimumRevocationEpoch;
        return this;
    }

    public bool IsTrustedGrantIssuer(string issuerBrainId, ReadOnlyMemory<byte> spki)
        => !string.IsNullOrWhiteSpace(issuerBrainId)
            && _trustedIssuers.TryGetValue(issuerBrainId, out var expected)
            && CryptographicOperations.FixedTimeEquals(expected, spki.Span);

    public long GetMinimumRevocationEpoch(string issuerBrainId)
        => !string.IsNullOrWhiteSpace(issuerBrainId) && _minimumEpochs.TryGetValue(issuerBrainId, out var epoch)
            ? epoch
            : 0;
}

public sealed class CapabilityGrantVerifier(
    TimeProvider? clock = null,
    ICapabilityGrantTrustPolicy? trustPolicy = null)
{
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);
    private const int MaxRateWindowKeys = 4096;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ICapabilityGrantTrustPolicy _trustPolicy = trustPolicy ?? DenyAllCapabilityGrantTrustPolicy.Instance;
    private readonly ConcurrentDictionary<(string GrantId, long MinuteBucket), int> _rateWindows = new();

    public CapabilityGrantVerifier(ICapabilityGrantTrustPolicy trustPolicy, TimeProvider? clock = null)
        : this(clock, trustPolicy ?? throw new ArgumentNullException(nameof(trustPolicy))) { }

    public static PeerCapabilityGrant MintGrant(
        string grantId, BrainId issuerBrainId, ECDsa issuerSigningKey, string subjectPeerId,
        ReadOnlySpan<byte> subjectPublicKeySpki, IReadOnlyList<string> allowedScopes, long maxStorageBytes,
        int maxRequestsPerMinute, DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc, long revocationEpoch = 0)
    {
        ArgumentNullException.ThrowIfNull(issuerSigningKey);
        var issuerSpki = issuerSigningKey.ExportSubjectPublicKeyInfo();
        var (scopes, subjectSpki, canonical) = CapabilityGrantCodec.PrepareMint(
            grantId, issuerBrainId, issuerSpki, subjectPeerId, subjectPublicKeySpki, allowedScopes,
            maxStorageBytes, maxRequestsPerMinute, issuedAtUtc, expiresAtUtc, revocationEpoch);
        var signature = issuerSigningKey.SignData(canonical, HashAlgorithmName.SHA256);
        return new PeerCapabilityGrant(grantId, issuerBrainId.Value, issuerSpki, subjectPeerId, subjectSpki, scopes,
            maxStorageBytes, maxRequestsPerMinute, issuedAtUtc, expiresAtUtc, revocationEpoch, signature);
    }

    public static async ValueTask<PeerCapabilityGrant> MintGrantAsync(
        string grantId, BrainId issuerBrainId, IBrainKeySigner issuerSigner, string subjectPeerId,
        byte[] subjectPublicKeySpki, IReadOnlyList<string> allowedScopes, long maxStorageBytes,
        int maxRequestsPerMinute, DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc,
        long revocationEpoch = 0, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(issuerSigner);
        ArgumentNullException.ThrowIfNull(subjectPublicKeySpki);
        var issuerKeys = await issuerSigner.GetPublicKeysAsync(issuerBrainId, ct).ConfigureAwait(false);
        var (scopes, subjectSpki, canonical) = CapabilityGrantCodec.PrepareMint(
            grantId, issuerBrainId, issuerKeys.SigningKey, subjectPeerId, subjectPublicKeySpki, allowedScopes,
            maxStorageBytes, maxRequestsPerMinute, issuedAtUtc, expiresAtUtc, revocationEpoch);
        var signature = await issuerSigner.SignDataAsync(issuerBrainId, canonical, ct).ConfigureAwait(false);
        return new PeerCapabilityGrant(grantId, issuerBrainId.Value, issuerKeys.SigningKey, subjectPeerId, subjectSpki, scopes,
            maxStorageBytes, maxRequestsPerMinute, issuedAtUtc, expiresAtUtc, revocationEpoch, signature);
    }

    public CapabilityGrantDecision Verify(
        PeerCapabilityGrant? grant, ReadOnlySpan<byte> authenticatedPeerSpki, string requiredScope,
        long projectedStorageBytes = 0, bool consumeRateBudget = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredScope);
        if (!CapabilityGrantCodec.HasValidShapeAndKeys(grant) || grant!.ExpiresAtUtc <= grant.IssuedAtUtc)
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.MalformedGrant);
        }
        if (!MatchesAuthenticatedPeer(grant, authenticatedPeerSpki)) { return CapabilityGrantDecision.Deny(CapabilityGrantFailure.PeerCertificateMismatch); }
        if (!_trustPolicy.IsTrustedGrantIssuer(grant.IssuerBrainId, grant.IssuerPublicKeySpki))
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.UntrustedIssuer);
        }
        if (!CapabilityGrantCodec.VerifySignature(grant)) { return CapabilityGrantDecision.Deny(CapabilityGrantFailure.InvalidSignature); }
        return CheckLimitsAndQuota(grant, requiredScope, projectedStorageBytes, consumeRateBudget);
    }

    public async ValueTask<CapabilityGrantDecision> VerifyAsync(
        PeerCapabilityGrant? grant, ReadOnlyMemory<byte> authenticatedPeerSpki, string requiredScope,
        long projectedStorageBytes = 0, bool consumeRateBudget = true, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredScope);
        if (!CapabilityGrantCodec.HasValidShapeAndKeys(grant) || grant!.ExpiresAtUtc <= grant.IssuedAtUtc)
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.MalformedGrant);
        }
        if (!MatchesAuthenticatedPeer(grant, authenticatedPeerSpki.Span)) { return CapabilityGrantDecision.Deny(CapabilityGrantFailure.PeerCertificateMismatch); }
        if (_trustPolicy is IAsyncCapabilityGrantTrustPolicy asyncTrustPolicy)
        {
            await asyncTrustPolicy.EnsureHydratedAsync(grant.IssuerBrainId, ct).ConfigureAwait(false);
        }
        if (!_trustPolicy.IsTrustedGrantIssuer(grant.IssuerBrainId, grant.IssuerPublicKeySpki))
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.UntrustedIssuer);
        }
        if (!CapabilityGrantCodec.VerifySignature(grant)) { return CapabilityGrantDecision.Deny(CapabilityGrantFailure.InvalidSignature); }
        return CheckLimitsAndQuota(grant, requiredScope, projectedStorageBytes, consumeRateBudget);
    }

    private CapabilityGrantDecision CheckLimitsAndQuota(
        PeerCapabilityGrant grant, string requiredScope, long projectedStorageBytes, bool consumeRateBudget)
    {
        var now = _clock.GetUtcNow();
        if (grant.IssuedAtUtc > now + MaxClockSkew) { return CapabilityGrantDecision.Deny(CapabilityGrantFailure.NotYetValid); }
        if (now >= grant.ExpiresAtUtc) { return CapabilityGrantDecision.Deny(CapabilityGrantFailure.Expired); }
        if (grant.RevocationEpoch < _trustPolicy.GetMinimumRevocationEpoch(grant.IssuerBrainId))
        {
            return CapabilityGrantDecision.Deny(CapabilityGrantFailure.RevokedEpoch);
        }
        if (!ScopeSatisfied(grant.AllowedScopes, requiredScope)) { return CapabilityGrantDecision.Deny(CapabilityGrantFailure.ScopeDenied); }
        if (projectedStorageBytes > grant.MaxStorageBytes) { return CapabilityGrantDecision.Deny(CapabilityGrantFailure.StorageQuotaExceeded); }
        if (consumeRateBudget && !TryConsumeRateBudget(grant, now)) { return CapabilityGrantDecision.Deny(CapabilityGrantFailure.RateLimited); }
        return CapabilityGrantDecision.Allow();
    }

    private bool TryConsumeRateBudget(PeerCapabilityGrant grant, DateTimeOffset now)
    {
        var bucket = now.ToUnixTimeSeconds() / 60;
        PruneRateWindows(bucket);
        var count = _rateWindows.AddOrUpdate((grant.GrantId, bucket), 1, static (_, existing) => existing + 1);
        return count <= grant.MaxRequestsPerMinute;
    }

    private static bool MatchesAuthenticatedPeer(PeerCapabilityGrant grant, ReadOnlySpan<byte> authenticatedPeerSpki)
        => !authenticatedPeerSpki.IsEmpty
            && (CryptographicOperations.FixedTimeEquals(authenticatedPeerSpki, grant.SubjectPublicKeySpki)
                || CryptographicOperations.FixedTimeEquals(authenticatedPeerSpki, grant.IssuerPublicKeySpki));

    private static bool ScopeSatisfied(string[] allowedScopes, string requiredScope)
        => Array.IndexOf(allowedScopes, requiredScope) >= 0
            || (string.Equals(requiredScope, MeshScopes.ShardRead, StringComparison.Ordinal)
                && Array.IndexOf(allowedScopes, MeshScopes.ShardReadWrite) >= 0);

    private void PruneRateWindows(long currentBucket)
    {
        if (_rateWindows.Count < 256) { return; }
        foreach (var key in _rateWindows.Keys)
        {
            if (key.MinuteBucket < currentBucket - 1) { _rateWindows.TryRemove(key, out _); }
        }
        if (_rateWindows.Count < MaxRateWindowKeys) { return; }
        foreach (var key in _rateWindows.Keys.OrderBy(static k => k.MinuteBucket).Take(_rateWindows.Count - (MaxRateWindowKeys / 2)))
        {
            _rateWindows.TryRemove(key, out _);
        }
    }
}
