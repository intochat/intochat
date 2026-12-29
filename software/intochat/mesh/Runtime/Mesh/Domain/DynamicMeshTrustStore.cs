using IntoChat.Sdk.Cloud.Mesh;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Sdk.Secrets;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.Sandbox.Catalog;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Domain;

internal sealed class DynamicMeshTrustStore(
    TimeProvider? clock = null,
    IPayloadEnvelopeSealer? custody = null,
    Func<string?, MeshStatusSnapshot?>? coldHydrator = null) : ICapabilityGrantTrustPolicy, IDisposable
{
    private const string LocalTlsCertAccount = "__mesh_tls__";
    private const string LocalTlsCertContext = "intochat.mesh.mtls-p256-pkcs8.v1";

    private readonly Lock _gate = new();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly IPayloadEnvelopeSealer? _custody = custody;
    private readonly Dictionary<string, BrainMeshTrustEntry> _brains = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, MeshPeerTarget> _outboundPeersById = new(StringComparer.Ordinal);
    private ECDsa? _localTlsKey;
    private X509Certificate2? _localTlsCert;
    private byte[] _localTlsSpki = [];

    public byte[] LocalNodeTlsSpki { get { _ = EnsureLocalCertificate(); return _localTlsSpki; } }

    public BrainId LocalBrainId => DynamicMeshIdentityHelper.DeriveGenesisBrainId(LocalNodeTlsSpki);

    public BrainDid LocalBrainDid => BrainDid.FromBrainId(LocalBrainId);

    public bool VerifyPeerIdentityProof(BrainIdentityProof proof)
        => DynamicMeshIdentityHelper.VerifyIdentityProof(proof);

    public X509Certificate2 GetOrCreateLocalNodeCertificate(
        out byte[]? newlySealedPkcs8, string nodeCommonName = "sovereign-mesh-node", byte[]? sealedPkcs8 = null)
    {
        newlySealedPkcs8 = null;
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            if (_localTlsCert is not null && now < new DateTimeOffset(_localTlsCert.NotAfter.ToUniversalTime(), TimeSpan.Zero).AddMinutes(-15))
            {
                return _localTlsCert;
            }

            newlySealedPkcs8 = EnsureLocalSigningKeyLoaded(sealedPkcs8);
            _localTlsCert?.Dispose();
            _localTlsCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(_localTlsKey!, nodeCommonName, now, TimeSpan.FromDays(30));
            return _localTlsCert;
        }
    }

    private byte[]? EnsureLocalSigningKeyLoaded(byte[]? sealedPkcs8)
    {
        if (_localTlsKey is not null) { return null; }
        byte[]? newlySealed = null;
        if (sealedPkcs8 is { Length: > 0 } && _custody is not null)
        {
            var pkcs8 = _custody.Unwrap(LocalTlsCertAccount, LocalTlsCertContext, sealedPkcs8);
            try { var key = ECDsa.Create(); key.ImportPkcs8PrivateKey(pkcs8, out _); _localTlsKey = key; }
            finally { CryptographicOperations.ZeroMemory(pkcs8); }
        }
        else
        {
            _localTlsKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            if (_custody is not null)
            {
                var pkcs8 = _localTlsKey.ExportPkcs8PrivateKey();
                try { newlySealed = _custody.Wrap(LocalTlsCertAccount, LocalTlsCertContext, pkcs8); }
                finally { CryptographicOperations.ZeroMemory(pkcs8); }
            }
        }

        _localTlsSpki = _localTlsKey.ExportSubjectPublicKeyInfo();
        return newlySealed;
    }

    public X509Certificate2 EnsureLocalCertificate() => GetOrCreateLocalNodeCertificate(out _, "sovereign-mesh-node", sealedPkcs8: null);

    public void SetExplicitLocalNodeIdentity(ECDsa key, X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(certificate);
        lock (_gate)
        {
            _localTlsCert?.Dispose();
            _localTlsKey?.Dispose();
            _localTlsKey = ECDsa.Create(key.ExportParameters(includePrivateParameters: true));
            _localTlsCert = certificate;
            _localTlsSpki = _localTlsKey.ExportSubjectPublicKeyInfo();
        }
    }

    public ECDsa ExportLocalSigningKeyCopy()
    {
        lock (_gate)
        {
            _ = EnsureLocalCertificate();
            return ECDsa.Create(_localTlsKey!.ExportParameters(includePrivateParameters: true));
        }
    }

    public void ApplySnapshot(BrainId brainId, byte[]? localOwnerSigningSpki, MeshStatusSnapshot mesh, IReadOnlyList<Friend>? friends = null)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (string.IsNullOrWhiteSpace(brainId.Value)) { throw new ArgumentException("BrainId is required.", nameof(brainId)); }

        var ownerSpkiCopy = localOwnerSigningSpki is { Length: > 0 } ? (byte[])localOwnerSigningSpki.Clone() : null;
        lock (_gate)
        {
            var peerSpkis = DynamicMeshTrustLookup.CollectPeerSpkis(localOwnerSigningSpki, mesh, _outboundPeersById);
            Dictionary<string, byte[]> friendIssuers;
            if (friends is not null)
            {
                friendIssuers = DynamicMeshTrustLookup.CollectFriendIssuers(friends, peerSpkis);
            }
            else if (_brains.TryGetValue(brainId.Value, out var existing))
            {
                friendIssuers = new Dictionary<string, byte[]>(existing.FriendIssuersByBrainId, StringComparer.Ordinal);
                foreach (var spki in friendIssuers.Values)
                {
                    peerSpkis.Add(spki);
                }
            }
            else
            {
                friendIssuers = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            }

            _brains[brainId.Value] = new BrainMeshTrustEntry(ownerSpkiCopy, mesh.RevocationEpoch, [.. peerSpkis], friendIssuers, mesh.Peers ?? []);
        }
    }

    public void UpdateMeshStateOnly(BrainId brainId, MeshStatusSnapshot mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        lock (_gate)
        {
            _ = _brains.TryGetValue(brainId.Value, out var existing);
            ApplySnapshot(brainId, existing?.LocalOwnerSpki, mesh, friends: null);
        }
    }

    private void EnsureHydrated(string? brainId = null)
    {
        if (coldHydrator is null) { return; }
        bool needsHydration;
        lock (_gate)
        {
            needsHydration = string.IsNullOrWhiteSpace(brainId)
                ? _brains.Count == 0
                : !_brains.ContainsKey(brainId);
        }

        if (!needsHydration) { return; }
        try
        {
            var targetId = string.IsNullOrWhiteSpace(brainId) ? LocalBrainId.Value : brainId;
            if (coldHydrator(targetId) is { } snapshot)
            {
                UpdateMeshStateOnly(new BrainId(targetId), snapshot);
            }
        }
        catch (InvalidOperationException)
        {
            // Silo may not be active during detached unit-test execution.
        }
        catch (TimeoutException)
        {
            // Silo may not be reachable during cold-start probes.
        }
    }

    public bool IsTrustedPeerSpki(ReadOnlyMemory<byte> candidateSpki)
    {
        if (candidateSpki.IsEmpty) { return false; }
        EnsureHydrated();
        lock (_gate)
        {
            return (_localTlsSpki.Length > 0 && CryptographicOperations.FixedTimeEquals(candidateSpki.Span, _localTlsSpki))
                || DynamicMeshTrustLookup.MatchesAnyPeerSpki(_brains.Values, candidateSpki.Span);
        }
    }

    public bool IsTrustedGrantIssuer(string issuerBrainId, ReadOnlyMemory<byte> issuerSpki)
    {
        if (string.IsNullOrWhiteSpace(issuerBrainId) || issuerSpki.IsEmpty) { return false; }
        EnsureHydrated(issuerBrainId);
        lock (_gate)
        {
            if (_brains.TryGetValue(issuerBrainId, out var localBrain)
                && localBrain.LocalOwnerSpki is { Length: > 0 } ownerSpki
                && CryptographicOperations.FixedTimeEquals(issuerSpki.Span, ownerSpki))
            {
                return true;
            }

            return DynamicMeshTrustLookup.IsFriendOrPeerIssuer(_brains.Values, issuerBrainId, issuerSpki.Span);
        }
    }

    public long GetMinimumRevocationEpoch(string issuerBrainId)
    {
        EnsureHydrated(issuerBrainId);
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(issuerBrainId) && _brains.TryGetValue(issuerBrainId, out var direct)) { return direct.RevocationEpoch; }
            return _brains.Values.Count == 0 ? 0L : _brains.Values.Max(static e => e.RevocationEpoch);
        }
    }

    public IReadOnlyList<MeshPeerTarget> GetRegisteredPeersForScope(string requiredScope)
    {
        lock (_gate)
        {
            return _brains.Values.SelectMany(static e => e.PeerTargets)
                .Where(p => p.AllowedScopes is not null && p.AllowedScopes.Contains(requiredScope, StringComparer.Ordinal))
                .ToList();
        }
    }

    public bool TryGetPeerForBrain(BrainId remoteBrain, string requiredScope, out MeshPeerTarget? target)
    {
        lock (_gate)
        {
            target = _brains.Values.SelectMany(static e => e.PeerTargets)
                .FirstOrDefault(p => string.Equals(p.PeerId, remoteBrain.Value, StringComparison.Ordinal)
                    && (p.AllowedScopes?.Contains(requiredScope, StringComparer.Ordinal) ?? false));
            return target is not null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _localTlsCert?.Dispose();
            _localTlsKey?.Dispose();
            _localTlsCert = null;
            _localTlsKey = null;
        }
    }
}
