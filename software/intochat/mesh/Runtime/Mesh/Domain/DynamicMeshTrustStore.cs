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

internal sealed class DynamicMeshTrustStore : IAsyncCapabilityGrantTrustPolicy, IDisposable
{
    public const int DefaultMaxNegativeCacheEntries = 1024;
    public static readonly TimeSpan DefaultNegativeCacheTtl = TimeSpan.FromSeconds(30);

    private const string LocalTlsCertAccount = "__mesh_tls__";
    private const string LocalTlsCertContext = "intochat.mesh.mtls-p256-pkcs8.v1";

    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private readonly IPayloadEnvelopeSealer? _custody;
    private readonly Func<string, CancellationToken, Task<MeshStatusSnapshot?>>? _asyncHydrator;
    private readonly TimeSpan _negativeCacheTtl;
    private readonly int _maxNegativeCacheEntries;
    private readonly Dictionary<string, BrainMeshTrustEntry> _brains = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, MeshPeerTarget> _outboundPeersById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task> _inFlightHydrations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedListNode<(string BrainId, DateTimeOffset ExpiresAtUtc)>> _negativeCache = new(StringComparer.Ordinal);
    private readonly LinkedList<(string BrainId, DateTimeOffset ExpiresAtUtc)> _negativeCacheOrder = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private bool _disposed;
    private ECDsa? _localTlsKey;
    private X509Certificate2? _localTlsCert;
    private byte[] _localTlsSpki = [];

    public DynamicMeshTrustStore(
        TimeProvider? clock = null,
        IPayloadEnvelopeSealer? custody = null,
        Func<string, CancellationToken, Task<MeshStatusSnapshot?>>? asyncHydrator = null,
        TimeSpan? negativeCacheTtl = null,
        int maxNegativeCacheEntries = DefaultMaxNegativeCacheEntries)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxNegativeCacheEntries);
        var resolvedTtl = negativeCacheTtl ?? DefaultNegativeCacheTtl;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(resolvedTtl, TimeSpan.Zero);

        _clock = clock ?? TimeProvider.System;
        _custody = custody;
        _asyncHydrator = asyncHydrator;
        _negativeCacheTtl = resolvedTtl;
        _maxNegativeCacheEntries = maxNegativeCacheEntries;
    }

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
            EvictNegativeCacheLocked(brainId.Value);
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

    public Task EnsureHydratedAsync(string? brainId = null, CancellationToken ct = default)
    {
        if (_asyncHydrator is null)
        {
            return Task.CompletedTask;
        }

        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled(ct);
        }

        var targetId = string.IsNullOrWhiteSpace(brainId) ? LocalBrainId.Value : brainId;
        var inflight = StartOrJoinHydration(targetId, requireAnyBrain: string.IsNullOrWhiteSpace(brainId), offloadToThreadPool: false);
        if (inflight is null)
        {
            return Task.CompletedTask;
        }

        return ct.CanBeCanceled ? inflight.WaitAsync(ct) : inflight;
    }

    internal int NegativeCacheCount
    {
        get
        {
            lock (_gate)
            {
                return _negativeCache.Count;
            }
        }
    }

    private Task? StartOrJoinHydration(string targetId, bool requireAnyBrain, bool offloadToThreadPool)
    {
        TaskCompletionSource? ownerTcs = null;
        Task inflight;
        CancellationToken hydrationCt;

        lock (_gate)
        {
            if (_disposed || _asyncHydrator is null)
            {
                return null;
            }

            var isHydrated = requireAnyBrain ? _brains.Count > 0 : _brains.ContainsKey(targetId);
            if (isHydrated || IsNegativelyCachedLocked(targetId, _clock.GetUtcNow()))
            {
                return null;
            }

            if (_inFlightHydrations.TryGetValue(targetId, out var existing))
            {
                inflight = existing;
                hydrationCt = CancellationToken.None;
            }
            else
            {
                ownerTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                inflight = ownerTcs.Task;
                _inFlightHydrations[targetId] = inflight;
                hydrationCt = _disposeCts.Token;
            }
        }

        if (ownerTcs is not null)
        {
            if (offloadToThreadPool)
            {
                ThreadPool.UnsafeQueueUserWorkItem(
                    static state => _ = state.Store.RunHydrationAsync(state.TargetId, state.Tcs, state.Ct),
                    (Store: this, TargetId: targetId, Tcs: ownerTcs, Ct: hydrationCt),
                    preferLocal: false);
            }
            else
            {
                _ = RunHydrationAsync(targetId, ownerTcs, hydrationCt);
            }
        }

        return inflight;
    }

    private async Task RunHydrationAsync(string targetId, TaskCompletionSource tcs, CancellationToken ct)
    {
        try
        {
            var snapshot = await _asyncHydrator!(targetId, ct).ConfigureAwait(false);
            if (snapshot is not null && !IsEmptySnapshot(snapshot))
            {
                UpdateMeshStateOnly(new BrainId(targetId), snapshot);
            }
            else
            {
                RecordNegativeCacheIfAbsent(targetId);
            }
        }
        catch (OperationCanceledException)
        {
            // Store disposal cancelled the in-flight hydration.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
            RecordNegativeCacheIfAbsent(targetId);
        }
        finally
        {
            lock (_gate)
            {
                if (_inFlightHydrations.TryGetValue(targetId, out var current) && ReferenceEquals(current, tcs.Task))
                {
                    _inFlightHydrations.Remove(targetId);
                }
            }

            _ = tcs.TrySetResult();
        }
    }

    private void RecordNegativeCacheIfAbsent(string targetId)
    {
        lock (_gate)
        {
            if (!_disposed && !_brains.ContainsKey(targetId))
            {
                RecordNegativeCacheLocked(targetId, _clock.GetUtcNow());
            }
        }
    }

    private static bool IsEmptySnapshot(MeshStatusSnapshot snapshot)
        => snapshot.RevocationEpoch == 0 && (snapshot.Peers is null || snapshot.Peers.Length == 0);

    private bool IsNegativelyCachedLocked(string brainId, DateTimeOffset now)
    {
        if (!_negativeCache.TryGetValue(brainId, out var node))
        {
            return false;
        }

        if (now < node.Value.ExpiresAtUtc)
        {
            return true;
        }

        _negativeCacheOrder.Remove(node);
        _negativeCache.Remove(brainId);
        return false;
    }

    private void RecordNegativeCacheLocked(string brainId, DateTimeOffset now)
    {
        if (_negativeCache.TryGetValue(brainId, out var existing))
        {
            _negativeCacheOrder.Remove(existing);
            _negativeCache.Remove(brainId);
        }

        while (_negativeCacheOrder.First is { } head && now >= head.Value.ExpiresAtUtc)
        {
            _negativeCacheOrder.RemoveFirst();
            _negativeCache.Remove(head.Value.BrainId);
        }

        while (_negativeCache.Count >= _maxNegativeCacheEntries && _negativeCacheOrder.First is { } oldest)
        {
            _negativeCacheOrder.RemoveFirst();
            _negativeCache.Remove(oldest.Value.BrainId);
        }

        var node = _negativeCacheOrder.AddLast((brainId, now + _negativeCacheTtl));
        _negativeCache[brainId] = node;
    }

    private void EvictNegativeCacheLocked(string brainId)
    {
        if (_negativeCache.Remove(brainId, out var node))
        {
            _negativeCacheOrder.Remove(node);
        }
    }

    public bool IsTrustedPeerSpki(ReadOnlyMemory<byte> candidateSpki)
    {
        if (candidateSpki.IsEmpty) { return false; }

        bool trusted;
        bool shouldWarmup;
        lock (_gate)
        {
            trusted = (_localTlsSpki.Length > 0 && CryptographicOperations.FixedTimeEquals(candidateSpki.Span, _localTlsSpki))
                || DynamicMeshTrustLookup.MatchesAnyPeerSpki(_brains.Values, candidateSpki.Span);
            shouldWarmup = _asyncHydrator is not null && _brains.Count == 0 && !_disposed;
        }

        if (shouldWarmup)
        {
            _ = StartOrJoinHydration(LocalBrainId.Value, requireAnyBrain: true, offloadToThreadPool: true);
        }

        return trusted;
    }

    public bool IsTrustedGrantIssuer(string issuerBrainId, ReadOnlyMemory<byte> issuerSpki)
    {
        if (string.IsNullOrWhiteSpace(issuerBrainId) || issuerSpki.IsEmpty) { return false; }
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
            if (_disposed) { return; }
            _disposed = true;
            _localTlsCert?.Dispose();
            _localTlsKey?.Dispose();
            _localTlsCert = null;
            _localTlsKey = null;
        }

        _disposeCts.Cancel();
        _disposeCts.Dispose();
    }
}
