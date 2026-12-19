using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Operations;
using DigitalBrain.Runtime.Http.Mesh;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Conformance.Storage;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.Mesh.Presentation;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.Infrastructure.Cloud;
using IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;
using IntoChat.OS.Modules.LocalDisk;
using IntoChat.OS.UI;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.UI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.Infrastructure;

public sealed class IntoChatCloudVfsAndMeshEdgeFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset FixedTime = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task IntoChatCloudVfsNeuron_SupportsReadWriteRangeUploadModeSwitchAndLruEvictionHydration()
    {
        var tempHome = PathConfinement.Normalize(Directory.CreateTempSubdirectory("vfs-neuron-home-").FullName);
        var tempProj = PathConfinement.Normalize(Directory.CreateTempSubdirectory("vfs-neuron-proj-").FullName);
        try
        {
            var brain = new BrainId("alice");
            var fakeRemote = new InMemoryCloudVfsBackend("cloud-1", CloudMeshShardVfsBackend.BackendKind);
            var resolver = new StubBackendResolver(fakeRemote);

            var services = new ServiceCollection()
                .AddSingleton<IOperations>(new InMemoryOperations())
                .AddSingleton(new BrainWorkspaceRoots(tempHome, Path.GetTempPath()))
                .AddSingleton(new ConfinedDiskCoordinator())
                .AddSingleton(new LocalVfsProjectionService(tempProj))
                .AddSingleton<ICloudVfsBackendResolver>(resolver)
                .BuildServiceProvider();

            await using var os = TestOS.Local(o => o.Services = services).Register<IntoChatCloudVfsNeuron>();
            var neuronId = new NeuronId(brain, IIntoChatCloud.TypeName, IIntoChatCloud.DefaultKey);
            var cloud = os.Get<IIntoChatCloud>(neuronId);
            var storage = os.Get<IStorage>(neuronId);
            var upload = os.Get<IStorageUpload>(neuronId);

            using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("alice", "alice", brain), Standing.Owner));

            var initial = await cloud.Status(Ct);
            Assert.Equal(IntoChatCloudMode.PrivateMeshOnly, initial.Mode);
            Assert.Equal(DeviceReplicaPolicy.SmartLruCache, initial.ReplicaPolicy);

            var roots = await storage.Roots(Ct);
            var root = Assert.Single(roots);

            var rootListing = await storage.List(root.Id, new ListQuery(PageSize: 20), Ct);
            Assert.Contains(rootListing.Items, static i => i.Name == "work" && i.Kind == ItemKind.Folder);
            Assert.Contains(rootListing.Items, static i => i.Name == "media" && i.Kind == ItemKind.Folder);
            Assert.Contains(rootListing.Items, static i => i.Name == "creations" && i.Kind == ItemKind.Folder);
            Assert.Contains(rootListing.Items, static i => i.Name == "shared" && i.Kind == ItemKind.Folder);

            var workFolder = rootListing.Items.Single(static i => i.Name == "work");

            // Write file #1 via ConnectionStorage (streaming over IStorageUpload across neuron boundary) + WritePlan.WriteFile
            var connStorage = new IntoChat.OS.Kernel.Composition.Capabilities.ConnectionStorage(
                storage,
                connectionKey: null,
                uploads: upload);
            var payloadA = Encoding.UTF8.GetBytes("Alpha-Document-Content-0123456789");
            ItemId fileAId;
            await using (var writer = await connStorage.OpenWrite(
                WritePlan.WriteFile(workFolder.Id, "alpha.txt", conflict: ConflictPolicy.Overwrite) with { Inline = null }, Ct))
            {
                await writer.Content.WriteAsync(payloadA, Ct);
                fileAId = await writer.Commit(Ct);
            }

            // Write file #2 directly via IStorageUpload chunked sessions
            var payloadB = Encoding.UTF8.GetBytes("Beta-Large-Chunked-Upload-Payload-ABCDEFGHIJKLMNOPQRSTUVWXYZ");
            var uploadSession = await upload.BeginUpload(
                WritePlan.WriteFile(workFolder.Id, "beta.bin", conflict: ConflictPolicy.Overwrite) with { Inline = null }, Ct);
            await upload.AppendUpload(uploadSession, 0, payloadB[..20], Ct);
            await upload.AppendUpload(uploadSession, 20, payloadB[20..], Ct);
            var fileBId = await upload.CommitUpload(uploadSession, payloadB.Length, Ct);

            // Stat, full Read, and ByteRange Read
            var statB = await storage.Stat(fileBId, Ct);
            Assert.Equal("beta.bin", statB.Name);
            Assert.Equal(payloadB.Length, statB.Size);

            var rangeContent = await storage.Read(fileBId, new ByteRange(5, 5), Ct);
            Assert.Equal("Large", Encoding.UTF8.GetString(rangeContent.Bytes.Span));

            // Configure backend + switch PrivateMeshOnly -> HybridMeshAndCloud with tight SmartLruCache limit so fileA is evicted locally!
            await cloud.UpsertBackend(new CloudStorageBackendSpec("cloud-1", CloudMeshShardVfsBackend.BackendKind, "Zero-Knowledge Cloud", true, null, true, "https://cloud.intochat.test"), Ct);
            var switched = await cloud.ConfigureMode(
                IntoChatCloudMode.HybridMeshAndCloud,
                DeviceReplicaPolicy.SmartLruCache,
                cacheLimitBytes: payloadB.Length, // room for beta.bin only; alpha.txt is older LRU and gets evicted from disk!
                Ct);
            Assert.Equal(IntoChatCloudMode.HybridMeshAndCloud, switched.Mode);

            var alphaPhysicalPath = Path.Combine(tempHome, "brains", "alice", "workspace", "work", "alpha.txt");
            Assert.False(File.Exists(alphaPhysicalPath));
            Assert.True(fakeRemote.ChunkCount >= 2);

            // Virtual Stat still succeeds while evicted, and Read transparently hydrates from remote CAS backend!
            var virtualStatA = await storage.Stat(fileAId, Ct);
            Assert.Equal("alpha.txt", virtualStatA.Name);
            Assert.Equal(payloadA.Length, virtualStatA.Size);

            var hydratedContent = await storage.Read(fileAId, null, Ct);
            Assert.Equal(payloadA, hydratedContent.Bytes.ToArray());
            Assert.True(File.Exists(alphaPhysicalPath));

            // Switch back to PrivateMeshOnly
            var backToMesh = await cloud.ConfigureMode(IntoChatCloudMode.PrivateMeshOnly, DeviceReplicaPolicy.FullReplica, null, Ct);
            Assert.Equal(IntoChatCloudMode.PrivateMeshOnly, backToMesh.Mode);
            Assert.Equal(DeviceReplicaPolicy.FullReplica, backToMesh.ReplicaPolicy);
        }
        finally
        {
            TryDelete(tempHome);
            TryDelete(tempProj);
        }
    }

    [Fact]
    public async Task MeshPeerCasAndCloudMeshShardBackends_SealVerifyAndRoundTripAgainstMockHttpHandler()
    {
        var handler = new MockCloudHttpHandler();
        using var httpClient = new HttpClient(handler);
        var encKey = RandomNumberGenerator.GetBytes(32);
        using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spkiBase64 = Convert.ToBase64String(signingKey.ExportSubjectPublicKeyInfo());
        var brainId = new BrainId("brain-cas");

        var chunkData = Encoding.UTF8.GetBytes("zero-knowledge-convergent-chunk-payload");
        var chunkSha = Convert.ToHexStringLower(SHA256.HashData(chunkData));

        var peerTarget = new MeshPeerTarget(
            PeerId: "peer-macbook",
            EndpointUri: "https://peer.mesh.test:7443",
            PeerSigningSpkiBase64: spkiBase64,
            AllowedScopes: [MeshScopes.ShardReadWrite, MeshScopes.ShardRead],
            MaxStorageBytes: 1024 * 1024,
            MaxRequestsPerMinute: 120);

        var meshBackend = new MeshPeerCasVfsBackend(
            brainId,
            () => [peerTarget],
            () => httpClient,
            encKey,
            () => ECDsa.Create(signingKey.ExportParameters(true)),
            new ManualClock(FixedTime));

        await meshBackend.PutChunkAsync(chunkSha, chunkData, Ct);
        Assert.Contains(handler.CapturedRequests, static r => r.Path.StartsWith("/mesh/v1/shards/", StringComparison.Ordinal) && r.HasGrantHeader);

        // Ciphertext on wire never contains plaintext
        Assert.All(handler.StoredBodies.Values, body =>
            Assert.DoesNotContain("zero-knowledge-convergent", Encoding.UTF8.GetString(body), StringComparison.Ordinal));

        var fetchedRange = await meshBackend.GetChunkAsync(chunkSha, new ByteRange(0, 14), Ct);
        Assert.Equal("zero-knowledge", Encoding.UTF8.GetString(fetchedRange!));

        // CloudMeshShardVfsBackend against IntoChat.Cloud /mesh/v1 wire
        var cloudBackend = new CloudMeshShardVfsBackend(
            "cloud-shards",
            new Uri("https://cloud.intochat.test"),
            brainId,
            () => httpClient,
            encKey,
            () => ECDsa.Create(signingKey.ExportParameters(true)),
            bearerToken: "tok_test_123",
            clock: new ManualClock(FixedTime));

        await cloudBackend.PutChunkAsync(chunkSha, chunkData, Ct);
        var manifest = new VfsCatalogManifest(
            brainId.Value,
            Sequence: 1,
            UpdatedAtUtc: FixedTime,
            Entries: [new VfsEntryManifest("/work/doc.txt", ItemKind.File, chunkData.Length, chunkSha, [new VfsChunkRef(chunkSha, 0, chunkData.Length)], FixedTime)]);
        await cloudBackend.PushManifestAsync(manifest, Ct);

        var restoredManifest = await cloudBackend.StatManifestAsync(brainId.Value, Ct);
        Assert.NotNull(restoredManifest);
        Assert.Contains(restoredManifest!.Entries, static e => e.VirtualPath == "/work/doc.txt");
        Assert.Contains(handler.CapturedRequests, static r => r.AuthScheme == "Bearer" && r.AuthParam == "tok_test_123");
    }

    [Fact]
    public async Task AzureFileShareAndS3CompatibleBackends_SignSharedKeyAndAwsSigV4WireRequestsCleanly()
    {
        var handler = new MockCloudHttpHandler();
        using var httpClient = new HttpClient(handler);
        var clock = new ManualClock(FixedTime);

        var chunkData = Encoding.UTF8.GetBytes("enterprise-cloud-byoc-chunk-0123456789");
        var chunkSha = Convert.ToHexStringLower(SHA256.HashData(chunkData));

        // 1. Azure File Share REST (SharedKey + x-ms-version + comp=range + Range header)
        var azureKeyBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var azureBackend = new AzureFileShareVfsBackend(
            "az-files",
            new Uri("https://intochatstore.file.core.windows.net/brainshare"),
            () => httpClient,
            accountName: "intochatstore",
            accountSharedKeyBase64: azureKeyBase64,
            clock: clock);

        await azureBackend.PutChunkAsync(chunkSha, chunkData, Ct);
        var azFetched = await azureBackend.GetChunkAsync(chunkSha, new ByteRange(0, 10), Ct);
        Assert.NotNull(azFetched);

        Assert.Contains(handler.CapturedRequests, static r =>
            r.Host == "intochatstore.file.core.windows.net"
            && r.AuthScheme == "SharedKey"
            && r.AuthParam!.StartsWith("intochatstore:", StringComparison.Ordinal)
            && r.MsVersion == AzureFileShareVfsBackend.MsVersion);
        Assert.Contains(handler.CapturedRequests, static r =>
            r.Host == "intochatstore.file.core.windows.net"
            && r.Query.Contains("comp=range", StringComparison.Ordinal));
        Assert.Contains(handler.CapturedRequests, static r =>
            r.Host == "intochatstore.file.core.windows.net"
            && r.RangeHeader == "bytes=0-9");

        // 2. S3 / Cloudflare R2 / MinIO AWS SigV4 REST
        var s3Backend = new S3CompatibleVfsBackend(
            "r2-bucket",
            new Uri("https://acct.r2.cloudflarestorage.com/intochat-vfs"),
            accessKeyId: "AKIAIOSFODNN7EXAMPLE",
            secretAccessKey: "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY",
            httpClientFactory: () => httpClient,
            region: "auto",
            clock: clock);

        await s3Backend.PutChunkAsync(chunkSha, chunkData, Ct);
        var s3Fetched = await s3Backend.GetChunkAsync(chunkSha, new ByteRange(11, 5), Ct);
        Assert.NotNull(s3Fetched);

        Assert.Contains(handler.CapturedRequests, static r =>
            r.Host == "acct.r2.cloudflarestorage.com"
            && r.AuthScheme == "AWS4-HMAC-SHA256"
            && r.AuthParam!.Contains("Credential=AKIAIOSFODNN7EXAMPLE/20261217/auto/s3/aws4_request", StringComparison.Ordinal)
            && r.AuthParam.Contains("SignedHeaders=host;x-amz-content-sha256;x-amz-date", StringComparison.Ordinal));
        Assert.Contains(handler.CapturedRequests, static r =>
            r.Host == "acct.r2.cloudflarestorage.com"
            && r.RangeHeader == "bytes=11-15");
    }

    [Fact]
    public async Task LocalVfsProjectionService_SyncsBidirectionallyAndRejectsSecretOrDotFiles()
    {
        var workspaceDir = PathConfinement.Normalize(Directory.CreateTempSubdirectory("vfs-proj-ws-").FullName);
        var userCloudDir = PathConfinement.Normalize(Directory.CreateTempSubdirectory("vfs-proj-user-").FullName);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(workspaceDir, "report.md"), "# Quarterly Summary", Ct);
            await File.WriteAllTextAsync(Path.Combine(workspaceDir, ".env"), "OPENAI_API_KEY=secret", Ct);
            await File.WriteAllTextAsync(Path.Combine(workspaceDir, "id_rsa.pem"), "PRIVATE KEY", Ct);

            Directory.CreateDirectory(Path.Combine(userCloudDir, "work"));
            await File.WriteAllTextAsync(Path.Combine(userCloudDir, "work", "from-user.txt"), "Dropped in ~/IntoChat Cloud", Ct);
            await File.WriteAllTextAsync(Path.Combine(userCloudDir, "secrets.json"), "{\"token\":\"bad\"}", Ct);

            var projection = new LocalVfsProjectionService(userCloudDir);
            var report = await projection.SyncBidirectionalAsync(workspaceDir, Ct);

            Assert.Equal(1, report.ExportedToUserFolderCount);
            Assert.Equal(1, report.ImportedFromUserFolderCount);
            Assert.True(report.SkippedSecretOrHiddenCount >= 3);

            Assert.True(File.Exists(Path.Combine(userCloudDir, "report.md")));
            Assert.True(File.Exists(Path.Combine(workspaceDir, "work", "from-user.txt")));

            // Secret and hidden files are never projected in either direction
            Assert.False(File.Exists(Path.Combine(userCloudDir, ".env")));
            Assert.False(File.Exists(Path.Combine(userCloudDir, "id_rsa.pem")));
            Assert.False(File.Exists(Path.Combine(workspaceDir, "secrets.json")));
        }
        finally
        {
            TryDelete(workspaceDir);
            TryDelete(userCloudDir);
        }
    }

    [Fact]
    public async Task LocalVfsProjectionService_PropagatesDeletionsViaTombstonesAndStreamsSha256()
    {
        var workspaceDir = PathConfinement.Normalize(Directory.CreateTempSubdirectory("vfs-tomb-ws-").FullName);
        var userCloudDir = PathConfinement.Normalize(Directory.CreateTempSubdirectory("vfs-tomb-user-").FullName);
        try
        {
            Directory.CreateDirectory(Path.Combine(workspaceDir, "work"));
            var wsDoc = Path.Combine(workspaceDir, "work", "notes.md");
            var projDoc = Path.Combine(userCloudDir, "work", "notes.md");
            var wsKeep = Path.Combine(workspaceDir, "work", "keep.md");
            var projKeep = Path.Combine(userCloudDir, "work", "keep.md");

            await File.WriteAllTextAsync(wsDoc, "v1-content", Ct);
            await File.WriteAllTextAsync(wsKeep, "same-content-for-hash-check", Ct);

            var projection = new LocalVfsProjectionService(userCloudDir);
            var first = await projection.SyncBidirectionalAsync(workspaceDir, Ct);
            Assert.Equal(2, first.ExportedToUserFolderCount);
            Assert.Equal(0, first.DeletedCount);
            Assert.True(File.Exists(projDoc));
            Assert.True(File.Exists(projKeep));

            // 1. Delete from user folder -> next sync deletes from workspace instead of resurrecting
            File.Delete(projDoc);
            var afterUserDelete = await projection.SyncBidirectionalAsync(workspaceDir, Ct);
            Assert.Equal(0, afterUserDelete.ExportedToUserFolderCount);
            Assert.Equal(0, afterUserDelete.ImportedFromUserFolderCount);
            Assert.Equal(1, afterUserDelete.DeletedCount);
            Assert.False(File.Exists(wsDoc));
            Assert.False(File.Exists(projDoc));

            // 2. Delete keep.md from workspace -> next sync deletes from user folder
            File.Delete(wsKeep);
            var afterWsDelete = await projection.SyncBidirectionalAsync(workspaceDir, Ct);
            Assert.Equal(1, afterWsDelete.DeletedCount);
            Assert.False(File.Exists(wsKeep));
            Assert.False(File.Exists(projKeep));

            // 3. Recreate notes.md with a newer timestamp -> clears tombstone and syncs
            await File.WriteAllTextAsync(wsDoc, "recreated-v2", Ct);
            File.SetLastWriteTimeUtc(wsDoc, DateTime.UtcNow.AddSeconds(5));
            var afterRecreate = await projection.SyncBidirectionalAsync(workspaceDir, Ct);
            Assert.Equal(1, afterRecreate.ExportedToUserFolderCount);
            Assert.Equal(0, afterRecreate.DeletedCount);
            Assert.True(File.Exists(projDoc));
            Assert.Equal("recreated-v2", await File.ReadAllTextAsync(projDoc, Ct));

            // 4. Touch mtime with identical content -> streaming SHA-256 detects equality and skips copy
            File.SetLastWriteTimeUtc(wsDoc, DateTime.UtcNow.AddSeconds(10));
            var afterTouchSameContent = await projection.SyncBidirectionalAsync(workspaceDir, Ct);
            Assert.Equal(0, afterTouchSameContent.ExportedToUserFolderCount);
            Assert.Equal(0, afterTouchSameContent.ImportedFromUserFolderCount);
            Assert.Equal(0, afterTouchSameContent.DeletedCount);
        }
        finally
        {
            TryDelete(workspaceDir);
            TryDelete(userCloudDir);
        }
    }

    [Fact]
    public async Task StunHolePuncherAndMeshOwnerEdgeEndpoints_VerifyRfc5389FramingAndOwnerEdgeTunnelAuthorization()
    {
        // 1. RFC 5389 STUN Binding Request + XOR-MAPPED-ADDRESS Response parsing
        var txId = RandomNumberGenerator.GetBytes(StunHolePuncher.TransactionIdBytes);
        var req = StunHolePuncher.BuildBindingRequest(txId);
        Assert.Equal(20, req.Length);
        Assert.Equal(StunHolePuncher.BindingRequestType, BinaryPrimitives.ReadUInt16BigEndian(req.AsSpan(0, 2)));
        Assert.Equal(StunHolePuncher.MagicCookie, BinaryPrimitives.ReadUInt32BigEndian(req.AsSpan(4, 4)));

        // Build valid RFC 5389 XOR-MAPPED-ADDRESS response for 203.0.113.42:51820
        var expectedIp = IPAddress.Parse("203.0.113.42");
        const ushort expectedPort = 51820;
        var resp = new byte[32];
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(0, 2), StunHolePuncher.BindingSuccessResponseType);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(2, 2), 12);
        BinaryPrimitives.WriteUInt32BigEndian(resp.AsSpan(4, 4), StunHolePuncher.MagicCookie);
        txId.CopyTo(resp.AsSpan(8, 12));
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(20, 2), StunHolePuncher.AttrXorMappedAddress);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(22, 2), 8);
        resp[24] = 0;
        resp[25] = 0x01; // IPv4
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(26, 2), (ushort)(expectedPort ^ (StunHolePuncher.MagicCookie >> 16)));
        var ipBytes = expectedIp.GetAddressBytes();
        Span<byte> cookieBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(cookieBytes, StunHolePuncher.MagicCookie);
        for (var i = 0; i < 4; i++) { resp[28 + i] = (byte)(ipBytes[i] ^ cookieBytes[i]); }

        Assert.True(StunHolePuncher.TryParseBindingResponse(resp, txId, out var parsedEp));
        Assert.Equal(new IPEndPoint(expectedIp, expectedPort), parsedEp);

        // Wrong transaction ID is rejected
        var wrongTx = RandomNumberGenerator.GetBytes(12);
        Assert.False(StunHolePuncher.TryParseBindingResponse(resp, wrongTx, out _));

        // 2. UserspaceWireGuardTunnelSupervisor keeps 0 WAN ports when 0 peers are paired
        var supervisor = new UserspaceWireGuardTunnelSupervisor(new MeshOptions { Enabled = true }, binaryResolver: _ => null);
        var idleStatus = await supervisor.ReconcilePeersAsync([], probeStun: false, Ct);
        Assert.Equal(0, idleStatus.OpenWanPortCount);
        Assert.Equal(MeshTunnelTransportMode.IdleZeroWanPorts, idleStatus.ActiveMode);

        // 3. Live Kestrel :7443 /mesh/v1/edge/{**path} enforces MeshScopes.OwnerEdgeTunnel + mTLS SPKI + request signature
        var now = DateTimeOffset.UtcNow;
        var ownerBrain = new BrainId("brain-owner");
        using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var laptopKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ownerSpki = ownerKey.ExportSubjectPublicKeyInfo();
        var laptopSpki = laptopKey.ExportSubjectPublicKeyInfo();

        using var serverCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(ownerKey, "brain-host", now, TimeSpan.FromHours(1));
        using var laptopCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(laptopKey, "owner-macbook", now, TimeSpan.FromHours(1));

        using var trust = new DynamicMeshTrustStore();
        using var trustCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(ownerKey, "brain-host", now, TimeSpan.FromHours(1));
        trust.SetExplicitLocalNodeIdentity(ownerKey, trustCert);
        trust.ApplySnapshot(
            ownerBrain,
            ownerSpki,
            new MeshStatusSnapshot(
                0,
                [new MeshPeerTarget("macbook-pro", "https://127.0.0.1:7443", Convert.ToBase64String(laptopSpki), [MeshScopes.OwnerEdgeTunnel, MeshScopes.ShardRead], 0, 120)],
                0));

        var certValidator = new PinnedPeerCertificateValidator(trust.IsTrustedPeerSpki);
        var grantVerifier = new CapabilityGrantVerifier(TimeProvider.System, trust.IsTrustedGrantIssuer, trust.GetMinimumRevocationEpoch);

        var meshPort = ReservePort();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ConfigureMeshMtlsEndpoint(meshPort, () => serverCert, certValidator, IPAddress.Loopback, tls13Only: true));
        builder.Services.AddSingleton(grantVerifier);

        await using var app = builder.Build();
        app.UseMeshPortIsolation(meshPort);
        app.MapOwnerEdge();
        await app.StartAsync(Ct);

        try
        {
            var baseUri = new Uri($"https://127.0.0.1:{meshPort}");
            var egress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                laptopCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([ownerSpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));
            using var client = egress.Client("laptop");

            // ShardRead grant WITHOUT MeshScopes.OwnerEdgeTunnel -> 403 Forbidden
            var shardOnlyGrant = CapabilityGrantVerifier.MintGrant(
                "g-shard-only",
                ownerBrain,
                ownerKey,
                "macbook-pro",
                laptopSpki,
                [MeshScopes.ShardRead],
                0,
                60,
                now.AddMinutes(-1),
                now.AddMinutes(10));
            using (var deniedReq = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "/mesh/v1/edge/status")))
            {
                deniedReq.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(shardOnlyGrant));
                using var deniedResp = await client.SendAsync(deniedReq, Ct);
                Assert.Equal(HttpStatusCode.Forbidden, deniedResp.StatusCode);
            }

            // Valid MeshScopes.OwnerEdgeTunnel grant + signed edge timestamp header -> 200 OK
            var edgeGrant = CapabilityGrantVerifier.MintGrant(
                "g-owner-edge",
                ownerBrain,
                ownerKey,
                "macbook-pro",
                laptopSpki,
                [MeshScopes.OwnerEdgeTunnel],
                0,
                60,
                now.AddMinutes(-1),
                now.AddMinutes(10));
            var ts = now.ToUnixTimeSeconds();
            var edgeSig = MeshOwnerEdgeEndpoints.SignEdgeRequest(laptopKey, "GET", "/brains/status", ts);
            using var okReq = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "/mesh/v1/edge/brains/status"));
            okReq.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(edgeGrant));
            okReq.Headers.TryAddWithoutValidation(MeshOwnerEdgeEndpoints.EdgeTimestampHeaderName, ts.ToString(System.Globalization.CultureInfo.InvariantCulture));
            okReq.Headers.TryAddWithoutValidation(MeshOwnerEdgeEndpoints.EdgeSignatureHeaderName, edgeSig);
            using var okResp = await client.SendAsync(okReq, Ct);
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
            var body = await okResp.Content.ReadAsStringAsync(Ct);
            Assert.Contains("macbook-pro", body, StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
            supervisor.Dispose();
        }
    }

    [Fact]
    public void SettingsDevicesAndDataSections_RenderTailscaleFreeMeshInviteAndIntoChatCloudModeSelectors()
    {
        var cloudSnap = new IntoChatCloudSnapshot(
            IntoChatCloudMode.HybridMeshAndCloud,
            DeviceReplicaPolicy.SmartLruCache,
            LocalUsedBytes: 1024,
            LocalQuotaBytes: 1024 * 1024,
            IndexedItemCount: 12,
            PairedMeshDeviceCount: 2,
            Backends: [],
            ProjectedLocalFolder: @"C:\Users\alice\IntoChat Cloud");
        var tunnelSnap = new MeshTunnelSupervisorStatus(
            MeshTunnelTransportMode.UserspaceWireGuard,
            PairedPeerCount: 2,
            OpenWanPortCount: 1,
            LocalWireGuardPublicKeyBase64: Convert.ToBase64String(new byte[32]),
            ActiveSocks5ProxyUri: "socks5://127.0.0.1:1055",
            ReflexiveEndpointHint: "203.0.113.42:51820",
            Routes: [new MeshPeerTunnelRoute("peer-mac", MeshTunnelTransportMode.UserspaceWireGuard, "https://10.254.0.2:7443", "203.0.113.99:51820", "socks5://127.0.0.1:1055", FixedTime)]);

        var state = new SettingsAppState
        {
            Section = "general",
            SubPage = "devices",
            Devices = new DevicesSettingsState
            {
                IntoChatCloud = cloudSnap,
                MeshTunnelStatus = tunnelSnap,
                SovereignPeerInviteUri = "intochat://peer/v1?eyJicmFpbklkIjoiYWxpY2UifQ",
                MeshStatus = new MeshStatusSnapshot(0, [new MeshPeerTarget("peer-mac", "https://10.254.0.2:7443", "", [], 0, 120)], 0),
            },
        };

        var ctx = new SettingsContext(
            state,
            state.General,
            new SettingsChildren(
                (k, _) => new Text(k),
                (k, _) => new Text(k),
                (k, _) => new Text(k),
                (k, _) => new Text(k)));

        var devicesJson = JsonSerializer.Serialize(new DevicesSection().Render("devices", ctx), RuntimeProtocol.OptionsFor(typeof(Node)));
        Assert.Contains("Tailscale-Free Sovereign Mesh Edge", devicesJson, StringComparison.Ordinal);
        Assert.Contains("intochat://peer/v1?eyJicmFpbklkIjoiYWxpY2UifQ", devicesJson, StringComparison.Ordinal);
        Assert.Contains("Userspace WireGuard", devicesJson, StringComparison.Ordinal);
        Assert.Contains("settings:cloud-vfs:mode:hybrid", devicesJson, StringComparison.Ordinal);
        Assert.Contains("settings:cloud-vfs:policy:lru", devicesJson, StringComparison.Ordinal);

        var filesJson = JsonSerializer.Serialize(new DataSection().Render("files", ctx), RuntimeProtocol.OptionsFor(typeof(Node)));
        Assert.Contains("IntoChat Cloud Virtual Filesystem", filesJson, StringComparison.Ordinal);
        Assert.Contains("files:cloud-vfs:mode:private-mesh", filesJson, StringComparison.Ordinal);
        Assert.Contains("files:cloud-vfs:mode:provisioned-cloud", filesJson, StringComparison.Ordinal);
        Assert.Contains("files:cloud-vfs:policy:stream", filesJson, StringComparison.Ordinal);
    }

    private static int ReservePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); } }
        catch (IOException) { }
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StubBackendResolver(ICloudVfsBackend backend) : ICloudVfsBackendResolver
    {
        public IReadOnlyList<ICloudVfsBackend> Resolve(
            BrainId brainId,
            IntoChatCloudMode mode,
            IReadOnlyList<CloudStorageBackendSpec> configuredSpecs,
            IReadOnlyList<MeshPeerTarget> meshPeers)
            => mode is IntoChatCloudMode.ProvisionedCloud or IntoChatCloudMode.HybridMeshAndCloud ? [backend] : [];
    }

    private sealed class InMemoryCloudVfsBackend(string id, string kind) : ICloudVfsBackend
    {
        private readonly ConcurrentDictionary<string, byte[]> _chunks = new(StringComparer.OrdinalIgnoreCase);
        private VfsCatalogManifest? _manifest;

        public string BackendId => id;
        public string Kind => kind;
        public bool IsConnected => true;
        public int ChunkCount => _chunks.Count;

        public Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
        {
            _chunks[chunkSha256] = bytes.ToArray();
            return Task.CompletedTask;
        }

        public Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
            => Task.FromResult(_chunks.TryGetValue(chunkSha256, out var b) ? LocalConfinedVfsBackend.SliceRange(b, range) : null);

        public Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
            => Task.FromResult(_manifest);

        public Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
        {
            _manifest = manifest;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<VfsEntryManifest>> ListRemoteEntriesAsync(string brainId, string? virtualFolderPrefix = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<VfsEntryManifest>>(_manifest?.Entries ?? []);
    }

    private sealed record CapturedWireRequest(
        string Method,
        string Host,
        string Path,
        string Query,
        string? AuthScheme,
        string? AuthParam,
        string? MsVersion,
        string? RangeHeader,
        bool HasGrantHeader);

    private sealed class MockCloudHttpHandler : HttpMessageHandler
    {
        public ConcurrentQueue<CapturedWireRequest> CapturedRequests { get; } = new();
        public ConcurrentDictionary<string, byte[]> StoredBodies { get; } = new(StringComparer.Ordinal);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var key = $"{uri.Host}{uri.AbsolutePath}";
            CapturedRequests.Enqueue(new CapturedWireRequest(
                request.Method.Method,
                uri.Host,
                uri.AbsolutePath,
                uri.Query,
                request.Headers.Authorization?.Scheme,
                request.Headers.Authorization?.Parameter,
                request.Headers.TryGetValues("x-ms-version", out var v) ? v.FirstOrDefault() : null,
                request.Headers.Range?.ToString() ?? (request.Headers.TryGetValues("x-ms-range", out var r) ? r.FirstOrDefault() : null),
                request.Headers.Contains(MeshHttpEndpoints.GrantHeaderName)));

            if (request.Method == HttpMethod.Head)
            {
                return new HttpResponseMessage(StoredBodies.ContainsKey(key) ? HttpStatusCode.OK : HttpStatusCode.NotFound);
            }

            if (request.Method == HttpMethod.Put)
            {
                var body = request.Content is not null ? await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false) : [];
                if (uri.Query.Contains("restype=directory", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.Created);
                }

                if (body.Length > 0 || !StoredBodies.ContainsKey(key))
                {
                    StoredBodies[key] = body;
                }

                return new HttpResponseMessage(HttpStatusCode.Created);
            }

            if (request.Method == HttpMethod.Get)
            {
                if (!StoredBodies.TryGetValue(key, out var stored))
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(stored),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
