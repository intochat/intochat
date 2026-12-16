using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Invocation;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.Mesh.Domain;

/// <summary>
/// Live zero-lag pinned NIST P-256 SPKI &amp; revocation epoch authority feeding both Kestrel inbound mTLS
/// (<see cref="PinnedPeerCertificateValidator"/>) and <see cref="CapabilityGrantVerifier"/> (<c>:7443 /mesh/v1</c>).
/// <list type="bullet">
/// <item>Fails closed on cold boot before trust hydration (<see cref="IsTrustedPeerSpki"/> and <see cref="IsTrustedGrantIssuer"/> return <see langword="false"/> when empty).</item>
/// <item>Updates synchronously (<c>0 ms</c> cache lag) whenever <see cref="MeshNeuron"/> registers/revokes a peer or bumps <c>RevocationEpoch</c>.</item>
/// <item>Mints and rotates the local node's self-signed NIST P-256 X.509 mTLS certificate sealed inside <see cref="IMasterKeyCustody"/>.</item>
/// </list>
/// </summary>
public sealed class DynamicMeshTrustStore : IDisposable
{
    private const string LocalTlsCertAccount = "__mesh_tls__";
    private const string LocalTlsCertContext = "intochat.mesh.mtls-p256-pkcs8.v1";

    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private readonly IMasterKeyCustody? _custody;
    private readonly Dictionary<string, BrainMeshTrustEntry> _brains = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, MeshPeerTarget> _outboundPeersById = new(StringComparer.Ordinal);
    private ECDsa? _localTlsKey;
    private X509Certificate2? _localTlsCert;
    private byte[] _localTlsSpki = [];

    public DynamicMeshTrustStore(TimeProvider? clock = null, IMasterKeyCustody? custody = null)
    {
        _clock = clock ?? TimeProvider.System;
        _custody = custody;
    }

    public byte[] LocalNodeTlsSpki
    {
        get
        {
            EnsureLocalCertificate();
            return _localTlsSpki;
        }
    }

    public X509Certificate2 GetOrCreateLocalNodeCertificate(
        out byte[]? newlySealedPkcs8,
        string nodeCommonName = "sovereign-mesh-node",
        byte[]? sealedPkcs8 = null)
    {
        newlySealedPkcs8 = null;
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            if (_localTlsCert is not null && now < new DateTimeOffset(_localTlsCert.NotAfter.ToUniversalTime(), TimeSpan.Zero).AddMinutes(-15))
            {
                return _localTlsCert;
            }

            if (_localTlsKey is null)
            {
                if (sealedPkcs8 is { Length: > 0 } && _custody is not null)
                {
                    var pkcs8 = _custody.Unwrap(LocalTlsCertAccount, LocalTlsCertContext, sealedPkcs8);
                    try
                    {
                        var key = ECDsa.Create();
                        key.ImportPkcs8PrivateKey(pkcs8, out _);
                        _localTlsKey = key;
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(pkcs8);
                    }
                }
                else
                {
                    _localTlsKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    if (_custody is not null)
                    {
                        var pkcs8 = _localTlsKey.ExportPkcs8PrivateKey();
                        try
                        {
                            newlySealedPkcs8 = _custody.Wrap(LocalTlsCertAccount, LocalTlsCertContext, pkcs8);
                        }
                        finally
                        {
                            CryptographicOperations.ZeroMemory(pkcs8);
                        }
                    }
                }

                _localTlsSpki = _localTlsKey.ExportSubjectPublicKeyInfo();
            }

            _localTlsCert?.Dispose();
            _localTlsCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
                _localTlsKey,
                nodeCommonName,
                now,
                TimeSpan.FromDays(30));
            return _localTlsCert;
        }
    }

    public X509Certificate2 EnsureLocalCertificate()
        => GetOrCreateLocalNodeCertificate(out _, "sovereign-mesh-node", sealedPkcs8: null);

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
            EnsureLocalCertificate();
            return ECDsa.Create(_localTlsKey!.ExportParameters(includePrivateParameters: true));
        }
    }

    public void ApplySnapshot(
        BrainId brainId,
        byte[]? localOwnerSigningSpki,
        MeshStatusSnapshot mesh,
        IReadOnlyList<Friend>? friends = null)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (string.IsNullOrWhiteSpace(brainId.Value))
        {
            throw new ArgumentException("BrainId is required.", nameof(brainId));
        }

        var peerSpkis = new List<byte[]>();
        if (localOwnerSigningSpki is { Length: > 0 })
        {
            BrainPublicKeyValidation.ValidateNistP256SigningKey(localOwnerSigningSpki);
            peerSpkis.Add((byte[])localOwnerSigningSpki.Clone());
        }

        _outboundPeersById.Clear();
        foreach (var peer in mesh.Peers ?? [])
        {
            if (string.IsNullOrWhiteSpace(peer.PeerSigningSpkiBase64))
            {
                continue;
            }

            var spki = Convert.FromBase64String(peer.PeerSigningSpkiBase64);
            BrainPublicKeyValidation.ValidateNistP256SigningKey(spki);
            peerSpkis.Add(spki);
            _outboundPeersById[peer.PeerId] = peer;
        }

        var friendIssuers = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (friends is not null)
        {
            foreach (var friend in friends)
            {
                if (friend.PublicKeys?.SigningKey is { Length: > 0 } fSpki)
                {
                    BrainPublicKeyValidation.ValidateNistP256SigningKey(fSpki);
                    peerSpkis.Add((byte[])fSpki.Clone());
                    if (!string.IsNullOrWhiteSpace(friend.Brain.Value))
                    {
                        friendIssuers[friend.Brain.Value] = (byte[])fSpki.Clone();
                    }
                }
            }
        }

        lock (_gate)
        {
            _brains[brainId.Value] = new BrainMeshTrustEntry(
                LocalOwnerSpki: localOwnerSigningSpki is { Length: > 0 } ? (byte[])localOwnerSigningSpki.Clone() : null,
                RevocationEpoch: mesh.RevocationEpoch,
                PinnedPeerSpkis: [.. peerSpkis],
                FriendIssuersByBrainId: friendIssuers,
                PeerTargets: mesh.Peers ?? []);
        }
    }

    public void UpdateMeshStateOnly(BrainId brainId, MeshStatusSnapshot mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        lock (_gate)
        {
            _brains.TryGetValue(brainId.Value, out var existing);
            ApplySnapshot(
                brainId,
                existing?.LocalOwnerSpki,
                mesh,
                friends: null);
            if (existing is not null && _brains.TryGetValue(brainId.Value, out var updated))
            {
                // Preserve hydrated Friend issuer SPKIs alongside the updated Mesh peer list & RevocationEpoch
                var mergedSpkis = updated.PinnedPeerSpkis.Concat(existing.FriendIssuersByBrainId.Values).ToArray();
                _brains[brainId.Value] = updated with
                {
                    PinnedPeerSpkis = mergedSpkis,
                    FriendIssuersByBrainId = existing.FriendIssuersByBrainId,
                };
            }
        }
    }

    public bool IsTrustedPeerSpki(ReadOnlyMemory<byte> candidateSpki)
    {
        if (candidateSpki.IsEmpty)
        {
            return false;
        }

        lock (_gate)
        {
            if (_localTlsSpki.Length > 0 && CryptographicOperations.FixedTimeEquals(candidateSpki.Span, _localTlsSpki))
            {
                return true;
            }

            foreach (var entry in _brains.Values)
            {
                foreach (var pinned in entry.PinnedPeerSpkis)
                {
                    if (CryptographicOperations.FixedTimeEquals(candidateSpki.Span, pinned))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public bool IsTrustedGrantIssuer(string issuerBrainId, ReadOnlyMemory<byte> issuerSpki)
    {
        if (string.IsNullOrWhiteSpace(issuerBrainId) || issuerSpki.IsEmpty)
        {
            return false;
        }

        lock (_gate)
        {
            // 1. Local owner brain issuing grants to itself/personal cluster or hosting its own shards
            if (_brains.TryGetValue(issuerBrainId, out var localBrain))
            {
                if (localBrain.LocalOwnerSpki is { Length: > 0 } ownerSpki
                    && CryptographicOperations.FixedTimeEquals(issuerSpki.Span, ownerSpki))
                {
                    return true;
                }
            }

            // 2. Registered peer or Friend brain issuing a grant for shards/compute/envelopes hosted on this node
            foreach (var entry in _brains.Values)
            {
                if (entry.FriendIssuersByBrainId.TryGetValue(issuerBrainId, out var friendSpki)
                    && CryptographicOperations.FixedTimeEquals(issuerSpki.Span, friendSpki))
                {
                    return true;
                }

                foreach (var peer in entry.PeerTargets)
                {
                    if (string.Equals(peer.PeerId, issuerBrainId, StringComparison.Ordinal)
                        && !string.IsNullOrWhiteSpace(peer.PeerSigningSpkiBase64))
                    {
                        var peerSpki = Convert.FromBase64String(peer.PeerSigningSpkiBase64);
                        if (CryptographicOperations.FixedTimeEquals(issuerSpki.Span, peerSpki))
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    public long GetMinimumRevocationEpoch(string issuerBrainId)
    {
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(issuerBrainId) && _brains.TryGetValue(issuerBrainId, out var direct))
            {
                return direct.RevocationEpoch;
            }

            // Any local brain epoch bump also raises the floor for inbound peer capability execution on this host
            var maxEpoch = 0L;
            foreach (var entry in _brains.Values)
            {
                if (entry.RevocationEpoch > maxEpoch)
                {
                    maxEpoch = entry.RevocationEpoch;
                }
            }

            return maxEpoch;
        }
    }

    public IReadOnlyList<MeshPeerTarget> GetRegisteredPeersForScope(string requiredScope)
    {
        lock (_gate)
        {
            var matches = new List<MeshPeerTarget>();
            foreach (var entry in _brains.Values)
            {
                foreach (var peer in entry.PeerTargets)
                {
                    if (peer.AllowedScopes is not null && peer.AllowedScopes.Contains(requiredScope, StringComparer.Ordinal))
                    {
                        matches.Add(peer);
                    }
                }
            }

            return matches;
        }
    }

    public bool TryGetPeerForBrain(BrainId remoteBrain, string requiredScope, out MeshPeerTarget? target)
    {
        lock (_gate)
        {
            foreach (var entry in _brains.Values)
            {
                foreach (var peer in entry.PeerTargets)
                {
                    if (string.Equals(peer.PeerId, remoteBrain.Value, StringComparison.Ordinal)
                        && (peer.AllowedScopes?.Contains(requiredScope, StringComparer.Ordinal) ?? false))
                    {
                        target = peer;
                        return true;
                    }
                }
            }
        }

        target = null;
        return false;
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

    private sealed record BrainMeshTrustEntry(
        byte[]? LocalOwnerSpki,
        long RevocationEpoch,
        byte[][] PinnedPeerSpkis,
        Dictionary<string, byte[]> FriendIssuersByBrainId,
        MeshPeerTarget[] PeerTargets);
}
