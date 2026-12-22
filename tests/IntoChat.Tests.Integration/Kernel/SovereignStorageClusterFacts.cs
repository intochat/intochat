using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using IntoChat.Capabilities.Mesh;
using IntoChat.Host.Custody;
using IntoChat.Host.Mesh;
using IntoChat.Host.Storage;
using IntoChat.Host.Strategies;
using IntoChat.Kernel.Composition.Kernel;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Storage;

namespace IntoChat.Tests.Integration.Kernel;

public sealed class SovereignStorageClusterFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ic-m1-cluster-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private SovereignHome CreateAmnesicHome()
        => new(SovereignPersistenceMode.PortableAmnesic, _tempRoot, IsInMemory: true, MasterKeyCustodyKind.EphemeralRam);

    private SovereignHome CreateDiskHome()
        => new(SovereignPersistenceMode.InstalledMainOs, _tempRoot, IsInMemory: false, MasterKeyCustodyKind.Tpm);

    [Fact]
    public async Task InMemoryBrainStateStore_SupportsOptimisticEtagConcurrencyAndClear()
    {
        var store = new InMemoryBrainStateStore();
        var brain = new BrainId("owner");
        var stamp1 = await store.WriteRecordAsync(brain, "Default", "neuron/owner/a", "state", Encoding.UTF8.GetBytes("{\"v\":1}"), "TestState", new BrainRecordStamp(false, 0, null), Ct);
        Assert.NotNull(stamp1.ETag);

        _ = await Assert.ThrowsAsync<InconsistentStateException>(() =>
            store.WriteRecordAsync(brain, "Default", "neuron/owner/a", "state", Encoding.UTF8.GetBytes("{\"v\":2}"), "TestState", new BrainRecordStamp(true, 1, "stale-etag"), Ct).AsTask());

        var stamp2 = await store.WriteRecordAsync(brain, "Default", "neuron/owner/a", "state", Encoding.UTF8.GetBytes("{\"v\":2}"), "TestState", stamp1, Ct);
        Assert.NotEqual(stamp1.ETag, stamp2.ETag);

        _ = await store.ClearRecordAsync(brain, "Default", "neuron/owner/a", "state", stamp2, Ct);
        Assert.Null(await store.ReadRecordAsync(brain, "Default", "neuron/owner/a", "state", Ct));
    }

    [Fact]
    public void SovereignStorageHosting_WiresAmnesicInMemoryStores_AndDefersStatefulDiskToEmbeddedPostgres()
    {
        var amnesicServices = new ServiceCollection();
        _ = amnesicServices.AddSingleton(CreateAmnesicHome());
        SovereignStorageHosting.ConfigureSovereignOrleansStores(amnesicServices, new ConfigurationBuilder().Build());
        Assert.Contains(amnesicServices, static d => d.ServiceType == typeof(IReminderTable));

        var diskServices = new ServiceCollection();
        _ = diskServices.AddSingleton(CreateDiskHome());
        SovereignStorageHosting.ConfigureSovereignOrleansStores(diskServices, new ConfigurationBuilder().Build());
        Assert.DoesNotContain(diskServices, static d => d.ServiceType == typeof(IReminderTable));
    }

    [Fact]
    public async Task ContinuousMeshBackupCoordinator_NormalizesMeshV1EndpointAndReplicates()
    {
        Assert.Equal(new Uri("https://cloud.intochat.io/mesh/v1"),
            ContinuousMeshBackupCoordinator.NormalizeMeshEndpointUri(new Uri("https://cloud.intochat.io")));

        var snapshotPath = Path.Combine(_tempRoot, "brain.vault.pgdump");
        _ = Directory.CreateDirectory(_tempRoot);
        await File.WriteAllBytesAsync(snapshotPath, Encoding.UTF8.GetBytes("postgres-vault-checkpoint"), Ct);

        using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var peerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var handler = new RecordingMeshHandler();
        var coordinator = new ContinuousMeshBackupCoordinator(new MeshBrainReplicator(new MeshPeerClient(new StaticHttpEgress(handler))));
        var target = new MeshPeerTarget("cloud-mesh", "https://cloud.intochat.io", Convert.ToBase64String(peerKey.ExportSubjectPublicKeyInfo()), [MeshScopes.ShardReadWrite, MeshScopes.ShardRead], 10_000_000, 120);
        var result = await coordinator.ReplicateToCloudMeshAsync(new BrainId("owner"), snapshotPath, new byte[32], ownerKey, target, ct: Ct);

        Assert.Equal(1, result.ReplicatedPeerCount);
        Assert.True(result.TotalShards >= 1);
        Assert.Contains(handler.Uris, static u => u.AbsolutePath.Contains("/mesh/v1/", StringComparison.Ordinal));
    }

    private sealed class StaticHttpEgress(HttpMessageHandler handler) : IntoChat.Capabilities.Http.IEgress
    {
        public HttpClient Client(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingMeshHandler : HttpMessageHandler
    {
        public List<Uri> Uris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is { } uri) { Uris.Add(uri); }
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("{\"accepted\":true}", Encoding.UTF8, "application/json"),
            });
        }
    }
}
