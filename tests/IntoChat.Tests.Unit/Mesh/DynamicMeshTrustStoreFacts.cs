using System.Security.Cryptography;
using IntoChat.Invocation;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Software.Mesh.Runtime.Mesh.Domain;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace IntoChat.Tests.Unit.Mesh;

public sealed class DynamicMeshTrustStoreFacts
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ColdIsTrustedPeerSpki_ReturnsImmediatelyWithoutBlocking_AndDeduplicatesBackgroundWarmup()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(FixedNow);
        using var peerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var peerSpki = peerKey.ExportSubjectPublicKeyInfo();
        using var peerCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(peerKey, "peer-1", FixedNow, TimeSpan.FromDays(1));

        var hydratorEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHydrator = new TaskCompletionSource<MeshStatusSnapshot?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hydratorCalls = 0;

        using var store = new DynamicMeshTrustStore(
            clock,
            asyncHydrator: async (_, _) =>
            {
                Interlocked.Increment(ref hydratorCalls);
                _ = hydratorEntered.TrySetResult();
                return await releaseHydrator.Task.ConfigureAwait(false);
            });

        var validator = new PinnedPeerCertificateValidator(store.IsTrustedPeerSpki, clock);

        // Cold TLS validation must return synchronously without blocking on the pending hydrator.
        for (var i = 0; i < 8; i++)
        {
            Assert.False(validator.Validate(peerCert));
        }

        await hydratorEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(1, Volatile.Read(ref hydratorCalls));

        var peerTarget = new MeshPeerTarget(
            PeerId: "peer-1",
            EndpointUri: "https://127.0.0.1:7443",
            PeerSigningSpkiBase64: Convert.ToBase64String(peerSpki),
            AllowedScopes: [MeshScopes.ShardRead],
            MaxStorageBytes: 1024,
            MaxRequestsPerMinute: 60);
        releaseHydrator.SetResult(new MeshStatusSnapshot(RevocationEpoch: 1, Peers: [peerTarget]));

        // Wait for the in-flight background warmup to apply the snapshot.
        await store.EnsureHydratedAsync(brainId: null, ct);

        Assert.True(validator.Validate(peerCert));
        Assert.Equal(1, Volatile.Read(ref hydratorCalls));
    }

    [Fact]
    public async Task WarmupService_WarmsTrustStoreBeforeFirstHandshake()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(FixedNow);
        using var peerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var peerSpki = peerKey.ExportSubjectPublicKeyInfo();
        using var peerCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(peerKey, "peer-warm", FixedNow, TimeSpan.FromDays(1));

        var hydratorCalls = 0;
        var peerTarget = new MeshPeerTarget(
            PeerId: "peer-warm",
            EndpointUri: "https://127.0.0.1:7443",
            PeerSigningSpkiBase64: Convert.ToBase64String(peerSpki),
            AllowedScopes: [MeshScopes.ShardRead],
            MaxStorageBytes: 1024,
            MaxRequestsPerMinute: 60);

        using var store = new DynamicMeshTrustStore(
            clock,
            asyncHydrator: (_, _) =>
            {
                Interlocked.Increment(ref hydratorCalls);
                return Task.FromResult<MeshStatusSnapshot?>(new MeshStatusSnapshot(RevocationEpoch: 2, Peers: [peerTarget]));
            });

        var warmup = new MeshTrustStoreWarmupService(store);
        await warmup.StartAsync(ct);
        await warmup.StopAsync(ct);

        var validator = new PinnedPeerCertificateValidator(store.IsTrustedPeerSpki, clock);
        Assert.True(validator.Validate(peerCert));
        Assert.Equal(1, Volatile.Read(ref hydratorCalls));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("empty")]
    [InlineData("exception")]
    public async Task UnknownIssuer_ConcurrentAndRepeatedVerifyAsync_TriggersSingleHydrationWithinTtl(string failureMode)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(FixedNow);
        var hydratorCalls = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var store = new DynamicMeshTrustStore(
            clock,
            asyncHydrator: async (_, _) =>
            {
                Interlocked.Increment(ref hydratorCalls);
                await gate.Task.ConfigureAwait(false);
                return failureMode switch
                {
                    "null" => null,
                    "empty" => new MeshStatusSnapshot(RevocationEpoch: 0, Peers: []),
                    _ => throw new TimeoutException("Simulated grain timeout."),
                };
            },
            negativeCacheTtl: TimeSpan.FromSeconds(30));

        var verifier = new CapabilityGrantVerifier(store, clock);
        using var issuerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var subjectKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var subjectSpki = subjectKey.ExportSubjectPublicKeyInfo();
        var grant = MintGrant("unknown-brain", issuerKey, subjectSpki);

        // Concurrent burst: single-flight deduplication must coalesce all concurrent lookups to 1 RPC.
        var concurrentTasks = Enumerable.Range(0, 16)
            .Select(_ => verifier.VerifyAsync(grant, subjectSpki, MeshScopes.ShardRead, ct: ct).AsTask())
            .ToArray();

        gate.SetResult();
        var concurrentDecisions = await Task.WhenAll(concurrentTasks);
        Assert.All(concurrentDecisions, d =>
        {
            Assert.False(d.Allowed);
            Assert.Equal(CapabilityGrantFailure.UntrustedIssuer, d.Failure);
        });
        Assert.Equal(1, Volatile.Read(ref hydratorCalls));

        // Repeated sequential requests within TTL: negative cache must serve all of them in memory (0 additional RPCs).
        for (var i = 0; i < 32; i++)
        {
            var decision = await verifier.VerifyAsync(grant, subjectSpki, MeshScopes.ShardRead, ct: ct);
            Assert.False(decision.Allowed);
            Assert.Equal(CapabilityGrantFailure.UntrustedIssuer, decision.Failure);
        }

        Assert.Equal(1, Volatile.Read(ref hydratorCalls));

        // After TTL elapses, a subsequent request is allowed to re-query the hydrator once.
        clock.Advance(TimeSpan.FromSeconds(31));
        var afterTtl = await verifier.VerifyAsync(grant, subjectSpki, MeshScopes.ShardRead, ct: ct);
        Assert.False(afterTtl.Allowed);
        Assert.Equal(CapabilityGrantFailure.UntrustedIssuer, afterTtl.Failure);
        Assert.Equal(2, Volatile.Read(ref hydratorCalls));
    }

    [Fact]
    public async Task ApplySnapshotAndUpdateMeshStateOnly_ImmediatelyEvictNegativeCacheEntry()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(FixedNow);
        var hydratorCalls = 0;

        using var store = new DynamicMeshTrustStore(
            clock,
            asyncHydrator: (_, _) =>
            {
                Interlocked.Increment(ref hydratorCalls);
                return Task.FromResult<MeshStatusSnapshot?>(null);
            },
            negativeCacheTtl: TimeSpan.FromMinutes(5));

        var verifier = new CapabilityGrantVerifier(store, clock);
        using var issuerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var subjectKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var issuerSpki = issuerKey.ExportSubjectPublicKeyInfo();
        var subjectSpki = subjectKey.ExportSubjectPublicKeyInfo();

        var grantA = MintGrant("brain-a", issuerKey, subjectSpki);
        var deniedA = await verifier.VerifyAsync(grantA, subjectSpki, MeshScopes.ShardRead, ct: ct);
        Assert.False(deniedA.Allowed);
        Assert.Equal(1, store.NegativeCacheCount);
        Assert.Equal(1, Volatile.Read(ref hydratorCalls));

        // Fresh snapshot pushed via ApplySnapshot immediately clears the negative entry and trusts the issuer.
        store.ApplySnapshot(new BrainId("brain-a"), issuerSpki, new MeshStatusSnapshot(RevocationEpoch: 0, Peers: []));
        Assert.Equal(0, store.NegativeCacheCount);

        var allowedA = await verifier.VerifyAsync(grantA, subjectSpki, MeshScopes.ShardRead, ct: ct);
        Assert.True(allowedA.Allowed);
        Assert.Equal(1, Volatile.Read(ref hydratorCalls));

        // Verify UpdateMeshStateOnly also immediately evicts negative cache entries.
        var grantB = MintGrant("brain-b", issuerKey, subjectSpki);
        var deniedB = await verifier.VerifyAsync(grantB, subjectSpki, MeshScopes.ShardRead, ct: ct);
        Assert.False(deniedB.Allowed);
        Assert.Equal(1, store.NegativeCacheCount);

        var peerTarget = new MeshPeerTarget(
            PeerId: "brain-b",
            EndpointUri: "https://127.0.0.1:7443",
            PeerSigningSpkiBase64: Convert.ToBase64String(issuerSpki),
            AllowedScopes: [MeshScopes.ShardRead],
            MaxStorageBytes: 1024,
            MaxRequestsPerMinute: 60);
        store.UpdateMeshStateOnly(new BrainId("brain-b"), new MeshStatusSnapshot(RevocationEpoch: 0, Peers: [peerTarget]));
        Assert.Equal(0, store.NegativeCacheCount);

        var allowedB = await verifier.VerifyAsync(grantB, subjectSpki, MeshScopes.ShardRead, ct: ct);
        Assert.True(allowedB.Allowed);
    }

    [Fact]
    public async Task NegativeCache_IsBoundedAndEvictsOldestEntriesFifo()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(FixedNow);
        var hydratorCalls = 0;

        using var store = new DynamicMeshTrustStore(
            clock,
            asyncHydrator: (_, _) =>
            {
                Interlocked.Increment(ref hydratorCalls);
                return Task.FromResult<MeshStatusSnapshot?>(null);
            },
            negativeCacheTtl: TimeSpan.FromMinutes(5),
            maxNegativeCacheEntries: 4);

        for (var i = 0; i < 10; i++)
        {
            await store.EnsureHydratedAsync($"forged-brain-{i}", ct);
        }

        Assert.Equal(4, store.NegativeCacheCount);
        Assert.Equal(10, Volatile.Read(ref hydratorCalls));

        // Most recent entries (6..9) remain negatively cached -> 0 new RPCs.
        await store.EnsureHydratedAsync("forged-brain-9", ct);
        Assert.Equal(10, Volatile.Read(ref hydratorCalls));

        // Oldest entry (0) was evicted -> triggers a fresh RPC and keeps count bounded at 4.
        await store.EnsureHydratedAsync("forged-brain-0", ct);
        Assert.Equal(11, Volatile.Read(ref hydratorCalls));
        Assert.Equal(4, store.NegativeCacheCount);
    }

    [Fact]
    public async Task VerifyAsync_HydratesValidIssuerAndEnforcesRevocationEpoch()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(FixedNow);
        using var issuerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var subjectKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var issuerSpki = issuerKey.ExportSubjectPublicKeyInfo();
        var subjectSpki = subjectKey.ExportSubjectPublicKeyInfo();

        var peerTarget = new MeshPeerTarget(
            PeerId: "brain-trusted",
            EndpointUri: "https://127.0.0.1:7443",
            PeerSigningSpkiBase64: Convert.ToBase64String(issuerSpki),
            AllowedScopes: [MeshScopes.ShardRead],
            MaxStorageBytes: 1024,
            MaxRequestsPerMinute: 60);

        using var store = new DynamicMeshTrustStore(
            clock,
            asyncHydrator: (brainId, _) => Task.FromResult<MeshStatusSnapshot?>(
                string.Equals(brainId, "brain-trusted", StringComparison.Ordinal)
                    ? new MeshStatusSnapshot(RevocationEpoch: 3, Peers: [peerTarget])
                    : null));

        var verifier = new CapabilityGrantVerifier(store, clock);

        var staleGrant = MintGrant("brain-trusted", issuerKey, subjectSpki, revocationEpoch: 2);
        var staleDecision = await verifier.VerifyAsync(staleGrant, subjectSpki, MeshScopes.ShardRead, ct: ct);
        Assert.False(staleDecision.Allowed);
        Assert.Equal(CapabilityGrantFailure.RevokedEpoch, staleDecision.Failure);

        var freshGrant = MintGrant("brain-trusted", issuerKey, subjectSpki, revocationEpoch: 3);
        var freshDecision = await verifier.VerifyAsync(freshGrant, subjectSpki, MeshScopes.ShardRead, ct: ct);
        Assert.True(freshDecision.Allowed);
    }

    private static PeerCapabilityGrant MintGrant(
        string issuerBrainId,
        ECDsa issuerKey,
        byte[] subjectSpki,
        long revocationEpoch = 0)
        => CapabilityGrantVerifier.MintGrant(
            grantId: $"grant-{issuerBrainId}-{revocationEpoch}",
            issuerBrainId: new BrainId(issuerBrainId),
            issuerSigningKey: issuerKey,
            subjectPeerId: "peer-1",
            subjectPublicKeySpki: subjectSpki,
            allowedScopes: [MeshScopes.ShardReadWrite],
            maxStorageBytes: 1024,
            maxRequestsPerMinute: 60,
            issuedAtUtc: FixedNow,
            expiresAtUtc: FixedNow.AddHours(1),
            revocationEpoch: revocationEpoch);
}
