using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.Mesh.Presentation;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Release.Distribution;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Components.Mesh;

public sealed class SovereignMeshMobileEdgeAndRelayFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LanMeshBeacon_WithActiveTrustStore_BroadcastsVerifiableSignedBeaconsOverRealUdp()
    {
        var port = 44500 + Random.Shared.Next(1, 400);
        using var trustA = new DynamicMeshTrustStore();
        using var trustB = new DynamicMeshTrustStore();
        var optsA = new MeshOptions { EnableLanDiscovery = true, LanDiscoveryPort = port, MeshPort = 7443 };
        var optsB = new MeshOptions { EnableLanDiscovery = true, LanDiscoveryPort = port, MeshPort = 7444 };

        await using var beaconA = new LanMeshBeacon(optsA, localBrainId: "pc-brain-alpha", trustStore: trustA);
        await using var beaconB = new LanMeshBeacon(optsB, localBrainId: "mobile-edge-beta", trustStore: trustB);

        await beaconA.StartAsync(Ct);
        await beaconB.StartAsync(Ct);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        IReadOnlyList<LanPeerInfo> peersSeenByB = [];
        while (DateTimeOffset.UtcNow < deadline)
        {
            peersSeenByB = beaconB.GetActivePeers();
            if (peersSeenByB.Any(p => p.BrainId == "pc-brain-alpha"))
            {
                break;
            }

            await Task.Delay(100, Ct);
        }

        var discovered = Assert.Single(peersSeenByB, p => p.BrainId == "pc-brain-alpha");
        Assert.Equal(7443, discovered.MeshPort);
    }

    [Fact]
    public async Task MeshOwnerEdgeGateway_DispatchesRealAuthenticatedKernelRoutesOverTls13Mtls7443_AndPreservesProbe()
    {
        var now = DateTimeOffset.UtcNow;
        var ownerBrain = new BrainId("brain-mobile-owner");
        using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var phoneKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ownerSpki = ownerKey.ExportSubjectPublicKeyInfo();
        var phoneSpki = phoneKey.ExportSubjectPublicKeyInfo();

        using var serverCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(ownerKey, "pc-brain-host", now, TimeSpan.FromHours(1));
        using var phoneCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(phoneKey, "iphone-edge", now, TimeSpan.FromHours(1));

        using var trust = new DynamicMeshTrustStore();
        using var trustCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(ownerKey, "pc-brain-host", now, TimeSpan.FromHours(1));
        trust.SetExplicitLocalNodeIdentity(ownerKey, trustCert);
        trust.ApplySnapshot(
            ownerBrain,
            ownerSpki,
            new MeshStatusSnapshot(
                0,
                [new MeshPeerTarget("iphone-edge", "https://127.0.0.1:7443", Convert.ToBase64String(phoneSpki), [MeshScopes.OwnerEdgeTunnel], 0, 240)],
                0));

        var certValidator = new PinnedPeerCertificateValidator(trust.IsTrustedPeerSpki);
        var grantVerifier = new CapabilityGrantVerifier(TimeProvider.System, trust.IsTrustedGrantIssuer, trust.GetMinimumRevocationEpoch);
        var meshPort = ReservePort();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AuthKeys.Posture] = "Open",
        });
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ConfigureMeshMtlsEndpoint(meshPort, () => serverCert, certValidator, IPAddress.Loopback, tls13Only: true));
        builder.Services.AddSingleton(grantVerifier);
        builder.Services.AddIdentity();

        await using var app = builder.Build();
        app.UseMeshPortIsolation(meshPort);
        app.UseMeshOwnerEdgeGateway();
        app.MapOwnerEdge();
        app.MapGet("/identity/session", (HttpContext http) =>
        {
            var principal = SessionPrincipal.PrincipalId(http.User);
            var brain = http.User.FindFirst(SessionClaims.Brain)?.Value;
            return Results.Ok(new { principalId = principal, brainId = brain });
        });
        await app.StartAsync(Ct);

        try
        {
            var baseUri = new Uri($"https://127.0.0.1:{meshPort}");
            var egress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                phoneCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([ownerSpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));
            using var client = egress.Client("iphone");

            var edgeGrant = CapabilityGrantVerifier.MintGrant(
                "g-mobile-edge",
                ownerBrain,
                ownerKey,
                "iphone-edge",
                phoneSpki,
                [MeshScopes.OwnerEdgeTunnel],
                0,
                120,
                now.AddMinutes(-1),
                now.AddMinutes(10));
            var ts = now.ToUnixTimeSeconds();

            // 1. Real Kernel route dispatch via /mesh/v1/edge/identity/session stamps authenticated owner!
            var sigSession = MeshOwnerEdgeEndpoints.SignEdgeRequest(phoneKey, "GET", "/identity/session", ts);
            using (var sessionReq = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "/mesh/v1/edge/identity/session")))
            {
                sessionReq.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(edgeGrant));
                sessionReq.Headers.TryAddWithoutValidation(MeshOwnerEdgeEndpoints.EdgeTimestampHeaderName, ts.ToString(System.Globalization.CultureInfo.InvariantCulture));
                sessionReq.Headers.TryAddWithoutValidation(MeshOwnerEdgeEndpoints.EdgeSignatureHeaderName, sigSession);
                using var sessionResp = await client.SendAsync(sessionReq, Ct);
                Assert.Equal(HttpStatusCode.OK, sessionResp.StatusCode);
                var json = await sessionResp.Content.ReadAsStringAsync(Ct);
                Assert.Contains("brain-mobile-owner", json, StringComparison.Ordinal);
            }

            // 2. Explicit probe path /mesh/v1/edge/brains/status continues returning MeshOwnerEdgeProbeDto
            var sigProbe = MeshOwnerEdgeEndpoints.SignEdgeRequest(phoneKey, "GET", "/brains/status", ts);
            using var probeReq = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "/mesh/v1/edge/brains/status"));
            probeReq.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(edgeGrant));
            probeReq.Headers.TryAddWithoutValidation(MeshOwnerEdgeEndpoints.EdgeTimestampHeaderName, ts.ToString(System.Globalization.CultureInfo.InvariantCulture));
            probeReq.Headers.TryAddWithoutValidation(MeshOwnerEdgeEndpoints.EdgeSignatureHeaderName, sigProbe);
            using var probeResp = await client.SendAsync(probeReq, Ct);
            Assert.Equal(HttpStatusCode.OK, probeResp.StatusCode);
            var probeBody = await probeResp.Content.ReadAsStringAsync(Ct);
            Assert.Contains("iphone-edge", probeBody, StringComparison.Ordinal);
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task BlindMeshRelay_WebSocketCarrier_SplicesOpaqueCiphertextOverPort443Framing()
    {
        var port = ReservePort();
        using var relay = new BlindMeshRelay();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.Services.AddSingleton(relay);

        await using var app = builder.Build();
        app.UseWebSockets();
        MeshOwnerEdgeMiddleware.MapBlindRelayWebSocket(app);
        await app.StartAsync(Ct);

        try
        {
            var wsUri = new Uri($"ws://127.0.0.1:{port}/mesh/v1/relay/ws");
            var pairSecret = RandomNumberGenerator.GetBytes(32);
            var token = BlindMeshRelay.DeriveRotatingRendezvousToken(pairSecret, DateTimeOffset.UtcNow);

            using var wsPc = new ClientWebSocket();
            using var wsPhone = new ClientWebSocket();
            await wsPc.ConnectAsync(wsUri, Ct);
            await wsPhone.ConnectAsync(wsUri, Ct);

            var regFrame = BlindMeshRelay.PackFrame(BlindMeshRelay.OpRegisterLeg, token, []);
            await wsPc.SendAsync(regFrame, WebSocketMessageType.Binary, true, Ct);
            await wsPhone.SendAsync(regFrame, WebSocketMessageType.Binary, true, Ct);

            var payloadToPc = Encoding.UTF8.GetBytes("E2EE_MOBILE_SWARM_APPROVAL_FRAME");
            var forwardFrame = BlindMeshRelay.PackFrame(BlindMeshRelay.OpForwardCiphertext, token, payloadToPc);
            var rxBuf = new byte[1024];
            using var rxTimeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            rxTimeout.CancelAfter(TimeSpan.FromSeconds(10));
            var rxTask = wsPc.ReceiveAsync(rxBuf, rxTimeout.Token);
            while (!rxTask.IsCompleted)
            {
                await wsPhone.SendAsync(forwardFrame, WebSocketMessageType.Binary, true, rxTimeout.Token);
                var finished = await Task.WhenAny(rxTask, Task.Delay(50, rxTimeout.Token));
                if (finished == rxTask) { break; }
            }

            var rxPc = await rxTask;
            Assert.Equal(WebSocketMessageType.Binary, rxPc.MessageType);
            Assert.Equal(BlindMeshRelay.FrameMagic, rxBuf[0]);
            Assert.Equal(BlindMeshRelay.OpForwardCiphertext, rxBuf[1]);
            Assert.Equal(payloadToPc, rxBuf.AsSpan(BlindMeshRelay.HeaderBytes, rxPc.Count - BlindMeshRelay.HeaderBytes).ToArray());

            await wsPc.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", Ct);
            await wsPhone.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", Ct);
        }
        finally
        {
            await app.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task KernelMeshSettingsPort_And_MobileDistributionPackager_EmitSignedInvitesAndroidAabAndSignedIosIpa()
    {
        using var trust = new DynamicMeshTrustStore();
        var meshOpts = new MeshOptions { Enabled = true, MeshPort = 7443, StunServerUri = "" };
        using var supervisor = new UserspaceWireGuardTunnelSupervisor(meshOpts, binaryResolver: _ => null);
        var portAdapter = new KernelMeshSettingsPort(meshOpts, trust, supervisor);

        var invite = await portAdapter.GenerateInviteAsync("owner", "Home Workstation", DateTimeOffset.UtcNow, Ct);
        Assert.True(SovereignPeerInviteUri.TryDecodeAndVerify(invite.Uri, out var verifiedCard));
        Assert.NotNull(verifiedCard);
        Assert.Equal("owner", verifiedCard!.BrainId);
        Assert.Equal(Convert.ToBase64String(trust.LocalNodeTlsSpki), verifiedCard.PeerSigningSpkiBase64);
        Assert.Contains("<svg", invite.QrSvg, StringComparison.OrdinalIgnoreCase);

        // Verify signed vs unsigned iOS build argument construction
        var unsignedArgs = FlutterToolchain.BuildIosArguments(release: true, codesign: false, uiBase: null);
        Assert.Equal(["build", "ios", "--release", "--no-codesign"], unsignedArgs);

        var signedArgs = FlutterToolchain.BuildIosArguments(
            release: true,
            codesign: true,
            uiBase: "https://app.intochat.io",
            exportOptionsPlist: "/tmp/ExportOptions.plist");
        Assert.Equal(
            ["build", "ipa", "--release", "--export-options-plist=/tmp/ExportOptions.plist", "--dart-define=INTOCHATOS_UI_BASE=https://app.intochat.io"],
            signedArgs);

        // Verify SkipFlutter packaging emits both APK + AAB for Android and signed IPA for iOS
        var tempRepo = Directory.CreateTempSubdirectory("intochat-mobile-pkg-");
        try
        {
            var uiDir = Path.Combine(tempRepo.FullName, "ui");
            Directory.CreateDirectory(Path.Combine(uiDir, "android", "app"));
            Directory.CreateDirectory(Path.Combine(uiDir, "ios", "Runner.xcodeproj"));
            await File.WriteAllTextAsync(Path.Combine(uiDir, "pubspec.yaml"), "name: test\n", Ct);
            await File.WriteAllTextAsync(Path.Combine(uiDir, "android", "app", "build.gradle.kts"), "// gradle\n", Ct);
            await File.WriteAllTextAsync(Path.Combine(uiDir, "ios", "Runner.xcodeproj", "project.pbxproj"), "// xcode\n", Ct);

            var apkDir = Path.Combine(uiDir, "build", "app", "outputs", "flutter-apk");
            var aabDir = Path.Combine(uiDir, "build", "app", "outputs", "bundle", "release");
            var ipaDir = Path.Combine(uiDir, "build", "ios", "ipa");
            Directory.CreateDirectory(apkDir);
            Directory.CreateDirectory(aabDir);
            Directory.CreateDirectory(ipaDir);
            await File.WriteAllTextAsync(Path.Combine(apkDir, "app-release.apk"), "fake-apk-binary", Ct);
            await File.WriteAllTextAsync(Path.Combine(aabDir, "app-release.aab"), "fake-aab-bundle", Ct);
            await File.WriteAllTextAsync(Path.Combine(ipaDir, "IntoChat.ipa"), "fake-signed-ipa", Ct);

            var outDir = Path.Combine(tempRepo.FullName, "out");
            await MobileDistributionPackager.PackMobileAsync(new DistributionOptions
            {
                RepoRoot = tempRepo.FullName,
                Platform = ClientPlatform.Android,
                SkipFlutter = true,
                AndroidBuildAppBundle = true,
                OutputDir = outDir,
                Stamp = new ReleaseStamp("1.6.0"),
            }, Ct);

            Assert.True(File.Exists(Path.Combine(outDir, "intochat-android.apk")));
            Assert.True(File.Exists(Path.Combine(outDir, "intochat-1.6.0-android.apk")));
            Assert.True(File.Exists(Path.Combine(outDir, "intochat-android.aab")));
            Assert.True(File.Exists(Path.Combine(outDir, "intochat-1.6.0-android.aab")));
            var androidSums = await File.ReadAllTextAsync(Path.Combine(outDir, "SHA256SUMS.android"), Ct);
            Assert.Contains("intochat-1.6.0-android.aab", androidSums, StringComparison.Ordinal);

            await MobileDistributionPackager.PackMobileAsync(new DistributionOptions
            {
                RepoRoot = tempRepo.FullName,
                Platform = ClientPlatform.Ios,
                SkipFlutter = true,
                IosCodesign = true,
                OutputDir = outDir,
                Stamp = new ReleaseStamp("1.6.0"),
            }, Ct);

            Assert.True(File.Exists(Path.Combine(outDir, "intochat-ios.ipa")));
            Assert.True(File.Exists(Path.Combine(outDir, "intochat-1.6.0-ios.ipa")));
        }
        finally
        {
            tempRepo.Delete(recursive: true);
        }
    }

    private static int ReservePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
