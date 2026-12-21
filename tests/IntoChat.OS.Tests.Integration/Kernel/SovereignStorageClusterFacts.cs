using System.Net;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Kernel.Composition.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.OS.Tests.Integration.Kernel;

public sealed class SovereignStorageClusterFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "ic-m1-cluster-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private SovereignHome CreateDiskHome()
        => new(SovereignPersistenceMode.InstalledMainOs, _tempRoot, IsInMemory: false, MasterKeyCustodyKind.Tpm);

    private static MembershipEntry CreateEntry(SiloAddress addr) => new()
    {
        SiloAddress = addr,
        Status = SiloStatus.Active,
        HostName = "localhost",
        SiloName = "silo-a",
        StartTime = DateTime.UtcNow,
        IAmAliveTime = DateTime.UtcNow,
    };

    [Fact]
    public async Task SqliteMembershipTable_SupportsInsertUpdateIAmAliveAndOptimisticConcurrencyAcrossReopen()
    {
        var home = CreateDiskHome();
        var custody = new ConfiguredMasterKeyCustody([.. Enumerable.Range(1, 32).Select(static i => (byte)i)]);
        var addr = SiloAddress.New(IPAddress.Loopback, 11111, 1);

        using (var store1 = new SqliteBrainStateStore(home, custody))
        {
            var table1 = new SqliteMembershipTable(store1);
            await table1.InitializeMembershipTable(true);
            var initial = await table1.ReadAll();
            var entry = CreateEntry(addr);
            Assert.True(await table1.InsertRow(entry, initial.Version.Next()));
            Assert.False(await table1.InsertRow(entry, initial.Version.Next()));

            var afterInsert = await table1.ReadAll();
            var (loadedEntry, rowEtag) = Assert.Single(afterInsert.Members);
            loadedEntry.IAmAliveTime = loadedEntry.IAmAliveTime.AddMinutes(1);
            await table1.UpdateIAmAlive(loadedEntry);
            loadedEntry.Status = SiloStatus.ShuttingDown;
            Assert.True(await table1.UpdateRow(loadedEntry, rowEtag, afterInsert.Version.Next()));
            Assert.False(await table1.UpdateRow(loadedEntry, rowEtag, afterInsert.Version.Next()));
        }

        using var store2 = new SqliteBrainStateStore(home, custody);
        var reopened = await new SqliteMembershipTable(store2).ReadRow(addr);
        Assert.Equal(SiloStatus.ShuttingDown, Assert.Single(reopened.Members).Item1.Status);
    }

    [Fact]
    public void SovereignStorageHosting_WiresSqliteMembershipForStandalone_AndSkipsAspireDev()
    {
        var standaloneServices = new ServiceCollection();
        _ = standaloneServices.AddSingleton(CreateDiskHome());
        SovereignStorageHosting.ConfigureSovereignOrleansStores(standaloneServices, new ConfigurationBuilder().Build());
        Assert.Contains(standaloneServices, static d => d.ServiceType == typeof(IMembershipTable));

        var aspireDevServices = new ServiceCollection();
        _ = aspireDevServices.AddSingleton(CreateDiskHome());
        var devConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Orleans:Clustering:ProviderType"] = "Development" })
            .Build();
        SovereignStorageHosting.ConfigureSovereignOrleansStores(aspireDevServices, devConfig);
        Assert.DoesNotContain(aspireDevServices, static d => d.ServiceType == typeof(IMembershipTable));
    }

    [Fact]
    public async Task ContinuousMeshBackupCoordinator_NormalizesMeshV1EndpointAndReplicates()
    {
        Assert.Equal(new Uri("https://cloud.intochat.io/mesh/v1"),
            ContinuousMeshBackupCoordinator.NormalizeMeshEndpointUri(new Uri("https://cloud.intochat.io")));

        var snapshotPath = Path.Combine(_tempRoot, "brain.vault.db");
        _ = Directory.CreateDirectory(_tempRoot);
        await File.WriteAllBytesAsync(snapshotPath, Encoding.UTF8.GetBytes("sqlite-vault-checkpoint"), Ct);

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

    private sealed class StaticHttpEgress(HttpMessageHandler handler) : DigitalBrain.Capabilities.Http.IEgress
    {
        public HttpClient Client(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingMeshHandler : HttpMessageHandler
    {
        public List<Uri> Uris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uris.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(request.Method == HttpMethod.Head ? HttpStatusCode.NotFound : HttpStatusCode.OK));
        }
    }
}
