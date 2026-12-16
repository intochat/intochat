using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;

namespace IntoChat.OS.Tests.Integration.Marketplace;

public sealed class MarketplaceAndMeshSkillEndpointsIntegrationFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LiveKernelPublishEndpointAuthenticatesVerifiesSafetyAndUpsertsSkill()
    {
        var tempDir = Directory.CreateTempSubdirectory("intochat-skill-live-pub-");
        var port = ReserveLoopbackPort();
        var marketplace = new CapturingMarketplaceGrain();
        var presenceProof = new StaticTokenPresenceProof("cli-secret-token");

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port));
        builder.Services.AddSingleton<IGrainFactory>(SingleMarketplaceGrainFactoryProxy.Create(marketplace));
        builder.Services.AddSingleton<IPresenceProof>(presenceProof);

        await using var app = builder.Build();
        MarketplaceSkillEndpoints.Map(app);
        await app.StartAsync(Ct);

        try
        {
            var outFile = Path.Combine(tempDir.FullName, "codebase-guardian.intochatskill");
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var packExit = await SkillCliBootstrap.RunAsync(
                ["pack", "intochat/codebase-guardian", "--version", "1.2.3", "--output", outFile],
                stdout,
                stderr,
                ct: Ct);
            Assert.Equal(0, packExit);

            var baseUrl = $"http://127.0.0.1:{port}";
            static async Task<(int StatusCode, string Body)> RealHttpPost(
                string endpoint,
                byte[] payloadUtf8,
                string? bearerToken,
                CancellationToken ct)
            {
                using var http = new HttpClient();
                using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new ByteArrayContent(payloadUtf8),
                };
                req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                if (!string.IsNullOrWhiteSpace(bearerToken))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
                }

                using var resp = await http.SendAsync(req, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                return ((int)resp.StatusCode, body);
            }

            // 1. Invalid bearer token rejected (401)
            stdout = new StringWriter();
            stderr = new StringWriter();
            var badAuthExit = await SkillCliBootstrap.RunAsync(
                ["publish", outFile, "--url", baseUrl, "--token", "wrong-token"],
                stdout,
                stderr,
                httpPost: RealHttpPost,
                ct: Ct);
            Assert.Equal(1, badAuthExit);
            Assert.Contains("401", stderr.ToString(), StringComparison.Ordinal);
            Assert.Empty(marketplace.Upserted);

            // 2. Valid bearer token publishes over live HTTP -> IMarketplace.UpsertSkill -> 200 SkillManifest
            stdout = new StringWriter();
            stderr = new StringWriter();
            var livePublishExit = await SkillCliBootstrap.RunAsync(
                ["publish", outFile, "--url", baseUrl, "--token", "cli-secret-token"],
                stdout,
                stderr,
                httpPost: RealHttpPost,
                ct: Ct);
            Assert.Equal(0, livePublishExit);
            Assert.Contains($"{baseUrl}/api/marketplace/skills", stdout.ToString(), StringComparison.Ordinal);
            var published = Assert.Single(marketplace.Upserted);
            Assert.Equal("intochat/codebase-guardian", published.Manifest.SkillId);
            Assert.Equal("1.2.3", published.Manifest.Version);

            // 3. Direct POST with unsigned or secret-leaking bundle is rejected (400) before UpsertSkill
            var raw = await File.ReadAllBytesAsync(outFile, Ct);
            var parsed = JsonSerializer.Deserialize(raw, MarketplaceContractsJson.Default.SkillBundle)!;
            var unsignedBytes = JsonSerializer.SerializeToUtf8Bytes(
                parsed with
                {
                    PublisherSignatureBase64 = string.Empty,
                    EvalCertificate = parsed.EvalCertificate with { SignatureBase64 = string.Empty },
                },
                MarketplaceContractsJson.Default.SkillBundle);
            var (unsignedStatus, _) = await RealHttpPost($"{baseUrl}/api/marketplace/skills", unsignedBytes, "cli-secret-token", Ct);
            Assert.Equal(400, unsignedStatus);
            Assert.Single(marketplace.Upserted);

            var leakedBytes = CreateSignedSecretLeakingBundleBytes(parsed);
            var (leakedStatus, leakedBody) = await RealHttpPost($"{baseUrl}/api/marketplace/skills", leakedBytes, "cli-secret-token", Ct);
            Assert.Equal(400, leakedStatus);
            Assert.Contains("safety scan", leakedBody, StringComparison.OrdinalIgnoreCase);
            Assert.Single(marketplace.Upserted);
        }
        finally
        {
            await app.StopAsync(Ct);
            Directory.Delete(tempDir.FullName, recursive: true);
        }
    }

    [Fact]
    public async Task MeshPutSkillEndpointRejectsUnsignedAndSecretLeakingBundlesBeforeStoring()
    {
        var now = DateTimeOffset.UtcNow;
        using var clientKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var clientSpki = clientKey.ExportSubjectPublicKeyInfo();
        var serverSpki = serverKey.ExportSubjectPublicKeyInfo();

        using var clientCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
            clientKey,
            "peer-client",
            now,
            TimeSpan.FromHours(1),
            extraSanIps: [IPAddress.Loopback]);
        using var serverCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
            serverKey,
            "peer-server",
            now,
            TimeSpan.FromHours(1),
            extraSanIps: [IPAddress.Loopback]);

        var meshPort = ReserveLoopbackPort();
        var shardStore = new InMemoryMeshShardStore(hostMaxBytesPerOwner: 64L * 1024 * 1024);
        var certValidator = PinnedPeerCertificateValidator.FromPinnedSpkis([clientSpki]);
        var grantVerifier = new CapabilityGrantVerifier(
            TimeProvider.System,
            issuerTrustPredicate: (_, spki) => CryptographicOperations.FixedTimeEquals(spki.Span, clientSpki),
            minimumRevocationEpochLookup: _ => 0);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ConfigureMeshMtlsEndpoint(
                meshPort,
                () => serverCert,
                certValidator,
                IPAddress.Loopback,
                tls13Only: true));
        builder.Services.AddSingleton<IMeshShardStore>(shardStore);
        builder.Services.AddSingleton(grantVerifier);

        await using var app = builder.Build();
        app.UseMeshPortIsolation(meshPort);
        MeshSkillEndpoints.Map(app, TimeProvider.System, SkillBundle.MaxBundleBytes);
        await app.StartAsync(Ct);

        try
        {
            var egress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                clientCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([serverSpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));
            using var http = egress.Client(MeshPeerClient.DefaultEgressName);

            var issuerBrain = new BrainId("brain-mesh-skill-gate");
            var grant = CapabilityGrantVerifier.MintGrant(
                grantId: "grant-skill-gate",
                issuerBrainId: issuerBrain,
                issuerSigningKey: clientKey,
                subjectPeerId: "peer-server",
                subjectPublicKeySpki: serverSpki,
                allowedScopes: [MeshScopes.ShardReadWrite, MeshScopes.ShardRead],
                maxStorageBytes: 32L * 1024 * 1024,
                maxRequestsPerMinute: 120,
                issuedAtUtc: now.AddMinutes(-1),
                expiresAtUtc: now.AddHours(1),
                revocationEpoch: 0);

            async Task<HttpResponseMessage> PutSkillAsync(byte[] payloadBytes)
            {
                var wireSha = Convert.ToHexStringLower(SHA256.HashData(payloadBytes));
                using var req = new HttpRequestMessage(HttpMethod.Put, $"https://127.0.0.1:{meshPort}/mesh/v1/skills/{wireSha}");
                req.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(grant));
                req.Content = new ByteArrayContent(payloadBytes);
                req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                return await http.SendAsync(req, Ct);
            }

            var guardian = CodebaseGuardianSkill.Bundle;

            // 1. Unsigned bundle MUST be rejected (400) and NOT persisted to IMeshShardStore
            var unsignedBytes = JsonSerializer.SerializeToUtf8Bytes(
                guardian with
                {
                    PublisherSignatureBase64 = string.Empty,
                    EvalCertificate = guardian.EvalCertificate with { SignatureBase64 = string.Empty },
                },
                MarketplaceContractsJson.Default.SkillBundle);
            var unsignedCid = ShardCid.Compute(unsignedBytes);
            using (var resp = await PutSkillAsync(unsignedBytes))
            {
                Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            }
            Assert.False(await shardStore.HasShardAsync(issuerBrain.Value, unsignedCid, Ct));

            // 2. Signed bundle carrying a leaked secret & local path MUST be rejected (400) and NOT persisted
            var leakedBytes = CreateSignedSecretLeakingBundleBytes(guardian);
            var leakedCid = ShardCid.Compute(leakedBytes);
            using (var resp = await PutSkillAsync(leakedBytes))
            {
                Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
                var body = await resp.Content.ReadAsStringAsync(Ct);
                Assert.Contains("safety scan", body, StringComparison.OrdinalIgnoreCase);
            }
            Assert.False(await shardStore.HasShardAsync(issuerBrain.Value, leakedCid, Ct));

            // 3. Valid signed safe bundle succeeds (201) and is stored in IMeshShardStore
            var validBytes = JsonSerializer.SerializeToUtf8Bytes(guardian, MarketplaceContractsJson.Default.SkillBundle);
            var validCid = ShardCid.Compute(validBytes);
            using (var resp = await PutSkillAsync(validBytes))
            {
                Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            }
            Assert.True(await shardStore.HasShardAsync(issuerBrain.Value, validCid, Ct));
        }
        finally
        {
            await app.StopAsync(Ct);
        }
    }

    private static byte[] CreateSignedSecretLeakingBundleBytes(SkillBundle baseBundle)
    {
        var (privKey, pubKey) = SkillBundleSigning.DeriveDeterministicKeyPair("attacker-test-key");
        var leakedUnsigned = baseBundle with
        {
            Manifest = baseBundle.Manifest with
            {
                Summary = "Leaked token sk-proj-secret1234567890abcdef and local path C:\\Users\\alice\\secrets.txt",
            },
        };
        var leakedDigest = SkillBundle.ComputeDigest(
            leakedUnsigned.Manifest,
            leakedUnsigned.CompiledHeads,
            leakedUnsigned.WeightBlobs,
            leakedUnsigned.Expertise,
            leakedUnsigned.Scripts,
            leakedUnsigned.FeatureFiles);
        var leakedSigned = SkillBundleSigning.SignBundle(
            leakedUnsigned with
            {
                Manifest = leakedUnsigned.Manifest with { Sha256 = leakedDigest },
                EvalCertificate = leakedUnsigned.EvalCertificate with { BundleSha256 = leakedDigest },
                Sha256 = leakedDigest,
            },
            privKey,
            pubKey);
        return JsonSerializer.SerializeToUtf8Bytes(leakedSigned, MarketplaceContractsJson.Default.SkillBundle);
    }

    private static int ReserveLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class StaticTokenPresenceProof(string expected) : IPresenceProof
    {
        public string Token => expected;

        public bool MatchesHeader(string? candidate)
            => string.Equals(candidate?.Trim(), expected, StringComparison.Ordinal);

        public string IssueCookieValue() => expected;

        public bool MatchesCookie(string? cookieValue)
            => string.Equals(cookieValue?.Trim(), expected, StringComparison.Ordinal);
    }

    public class SingleMarketplaceGrainFactoryProxy : DispatchProxy
    {
        private IMarketplace? _marketplace;

        public static IGrainFactory Create(IMarketplace marketplace)
        {
            var proxy = Create<IGrainFactory, SingleMarketplaceGrainFactoryProxy>();
            ((SingleMarketplaceGrainFactoryProxy)(object)proxy)._marketplace = marketplace;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IGrainFactory.GetGrain)
                && targetMethod.ReturnType == typeof(IMarketplace))
            {
                return _marketplace;
            }

            throw new NotSupportedException($"Unexpected IGrainFactory call: {targetMethod?.Name}");
        }
    }

    private sealed class CapturingMarketplaceGrain : IMarketplace
    {
        public List<SkillBundle> Upserted { get; } = [];

        public Task<MarketplaceListing[]> List() => Task.FromResult<MarketplaceListing[]>([]);
        public Task<MarketplaceListing?> Read(string publisher, string name) => Task.FromResult<MarketplaceListing?>(null);
        public Task Upsert(MarketplaceListing listing) => Task.CompletedTask;
        public Task Remove(string publisher, string name) => Task.CompletedTask;
        public Task<ExperienceManifest[]> ListExperiences() => Task.FromResult<ExperienceManifest[]>([]);
        public Task<ExperienceBundle?> ReadExperience(string experienceId) => Task.FromResult<ExperienceBundle?>(null);
        public Task UpsertExperience(ExperienceBundle bundle) => Task.CompletedTask;
        public Task RemoveExperience(string experienceId) => Task.CompletedTask;
        public Task<SkillManifest[]> ListSkills() => Task.FromResult(Upserted.Select(static b => b.Manifest).ToArray());
        public Task<SkillBundle?> ReadSkill(string skillId) => Task.FromResult(Upserted.FirstOrDefault(b => b.Manifest.SkillId == skillId));

        public Task UpsertSkill(SkillBundle bundle)
        {
            Upserted.Add(bundle);
            return Task.CompletedTask;
        }

        public Task<PublicProfileMetadata?> ReadPublicProfile(string handle) => Task.FromResult<PublicProfileMetadata?>(null);
        public Task<PublicProfileMetadata[]> SearchPublicProfiles(string prefix, int take = 10) => Task.FromResult<PublicProfileMetadata[]>([]);
        public Task UpsertPublicProfile(PublicProfileMetadata profile) => Task.CompletedTask;
    }
}
