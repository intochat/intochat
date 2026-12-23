using System.Security.Cryptography;
using System.Text;
using IntoChat.Capabilities.Mesh;
using IntoChat.Host.Mesh;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;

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
