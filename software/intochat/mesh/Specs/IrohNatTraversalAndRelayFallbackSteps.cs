using System.Diagnostics.Metrics;
using System.Text;
using IntoChat.Invocation;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Software.Mesh.Runtime.Mesh.Domain;
using IntoChat.Software.Mesh.Runtime.Mesh.Transport;
using IntoChat.Telemetry;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Mesh.Specs;

[Binding]
public sealed class IrohNatTraversalAndRelayFallbackSteps : IDisposable
{
    private IrohNodeHost? _nodeA;
    private IrohNodeHost? _nodeB;
    private DynamicMeshTrustStore? _trustA;
    private DynamicMeshTrustStore? _trustB;
    private IrohMeshTransport? _transportA;
    private IrohMeshTransport? _transportB;
    private BrainEnvelope? _sentEnvelope;
    private MeterListener? _meterListener;
    private int _pathCount;
    private int _rttSamples;
    private string? _decryptedMlsMessage;
    private byte[]? _secretA;
    private byte[]? _secretB;
    private byte[]? _fetchedBlob;
    private byte[]? _originalBlob;

    [Given("Peer A and Peer B start intochat_net nodes with Ed25519 identities")]
    public void GivenTwoPeersStartIrohNodes()
    {
        _nodeA = new IrohNodeHost("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "loopback");
        _nodeB = new IrohNodeHost("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "loopback");

        _trustA = new DynamicMeshTrustStore(TimeProvider.System);
        _trustB = new DynamicMeshTrustStore(TimeProvider.System);
        _ = _trustA.EnsureLocalCertificate();
        _ = _trustB.EnsureLocalCertificate();

        var peerBTarget = new MeshPeerTarget(
            PeerId: "peer-b",
            EndpointUri: $"iroh://{_nodeB.BoundEndpointAddr}",
            PeerSigningSpkiBase64: Convert.ToBase64String(_trustB.LocalNodeTlsSpki),
            AllowedScopes: [MeshScopes.EnvelopeRelay],
            MaxStorageBytes: 0,
            MaxRequestsPerMinute: 120)
        {
            IrohNodeId = _nodeB.BoundEndpointAddr,
        };

        var peerATarget = new MeshPeerTarget(
            PeerId: "peer-a",
            EndpointUri: $"iroh://{_nodeA.BoundEndpointAddr}",
            PeerSigningSpkiBase64: Convert.ToBase64String(_trustA.LocalNodeTlsSpki),
            AllowedScopes: [MeshScopes.EnvelopeRelay],
            MaxStorageBytes: 0,
            MaxRequestsPerMinute: 120)
        {
            IrohNodeId = _nodeA.BoundEndpointAddr,
        };

        _trustA.ApplySnapshot(new BrainId("peer-a"), _trustA.LocalNodeTlsSpki, new MeshStatusSnapshot(0, [peerBTarget]));
        _trustB.ApplySnapshot(new BrainId("peer-b"), _trustB.LocalNodeTlsSpki, new MeshStatusSnapshot(0, [peerATarget]));
        // Allow peer-a as trusted grant issuer on peer-b
        _trustB.ApplySnapshot(new BrainId("peer-a"), _trustA.LocalNodeTlsSpki, new MeshStatusSnapshot(0, [peerATarget]));

        var verifierA = new CapabilityGrantVerifier(_trustA, TimeProvider.System);
        var verifierB = new CapabilityGrantVerifier(_trustB, TimeProvider.System);
        var dummyClient = new MeshPeerClient(new NoOpEgress());
        _transportA = new IrohMeshTransport(_trustA, dummyClient, verifierA, _nodeA, TimeProvider.System);
        _transportB = new IrohMeshTransport(_trustB, dummyClient, verifierB, _nodeB, TimeProvider.System);
    }

    [When("Peer A sends a signed BrainEnvelope to Peer B by NodeId")]
    public async Task WhenPeerASendsBrainEnvelope()
    {
        _pathCount = 0;
        _rttSamples = 0;
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName
                    && (instrument.Name == "intochat.mesh.connection_path" || instrument.Name == "intochat.mesh.quic_rtt_ms"))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((inst, val, _, _) =>
        {
            if (inst.Name == "intochat.mesh.connection_path")
            {
                Interlocked.Add(ref _pathCount, (int)val);
            }
        });
        _meterListener.SetMeasurementEventCallback<double>((inst, _, _, _) =>
        {
            if (inst.Name == "intochat.mesh.quic_rtt_ms")
            {
                Interlocked.Increment(ref _rttSamples);
            }
        });
        _meterListener.Start();

        _sentEnvelope = new BrainEnvelope(
            From: new BrainId("peer-a"),
            To: new BrainId("peer-b"),
            MessageId: "msg-iroh-001",
            EphemeralPublicKey: [1, 2, 3, 4],
            Nonce: new byte[12],
            Tag: new byte[16],
            Ciphertext: Encoding.UTF8.GetBytes("e2ee-ciphertext-over-iroh"),
            Signature: [9, 8, 7, 6],
            SentAtUtc: TimeProvider.System.GetUtcNow(),
            OneWay: true);

        var delivered = await _transportA!.TryDeliverDirectAsync(_sentEnvelope);
        Assert.NotNull(delivered);
    }

    [Then("Peer B verifies the PeerCapabilityGrant and receives the envelope without any public IP")]
    public void ThenPeerBVerifiesAndReceives()
    {
        var received = _transportB!.DrainAndVerifyInboundEnvelopes(_nodeB!, "peer-b");
        Assert.Single(received);
        Assert.Equal(_sentEnvelope!.MessageId, received[0].MessageId);
        Assert.Equal(_sentEnvelope.Ciphertext, received[0].Ciphertext);
    }

    [Then("telemetry records intochat.mesh.connection_path and intochat.mesh.quic_rtt_ms")]
    public void ThenTelemetryRecordsConnectionPathAndRtt()
    {
        Assert.True(Volatile.Read(ref _pathCount) >= 1, "Expected intochat.mesh.connection_path >= 1.");
        Assert.True(Volatile.Read(ref _rttSamples) >= 1, "Expected intochat.mesh.quic_rtt_ms >= 1.");
        _meterListener?.Dispose();
        _meterListener = null;
    }

    [When("Peer A and Peer B establish an OpenMLS group and transfer a BLAKE3 blob")]
    public void WhenPeersEstablishOpenMlsAndTransferBlob()
    {
        var alice = IntoChatNetInterop.CreateMlsClient("peer-a@intochat");
        var bob = IntoChatNetInterop.CreateMlsClient("peer-b@intochat");
        Assert.NotEqual(nint.Zero, alice);
        Assert.NotEqual(nint.Zero, bob);
        try
        {
            Assert.Equal(0, IntoChatNetInterop.CreateMlsGroup(alice, "space-stage10"));

            var bobKp = new byte[4096];
            var kpLen = IntoChatNetInterop.CreateKeyPackage(bob, bobKp, bobKp.Length);
            Assert.True(kpLen > 0);

            var welcome = new byte[8192];
            var commit = new byte[8192];
            Assert.Equal(
                0,
                IntoChatNetInterop.AddMlsMember(
                    alice,
                    "space-stage10",
                    bobKp.AsSpan(0, kpLen),
                    kpLen,
                    welcome,
                    welcome.Length,
                    commit,
                    commit.Length,
                    out var welcomeLen,
                    out _));
            Assert.True(welcomeLen > 0);

            var gidBuf = new byte[128];
            var gidLen = IntoChatNetInterop.JoinMlsGroupFromWelcome(bob, welcome.AsSpan(0, welcomeLen), welcomeLen, gidBuf, gidBuf.Length);
            Assert.Equal("space-stage10", Encoding.UTF8.GetString(gidBuf, 0, gidLen));

            var plaintext = Encoding.UTF8.GetBytes("hello-openmls-rfc9420");
            var ct = new byte[4096];
            var ctLen = IntoChatNetInterop.EncryptMlsMessage(alice, "space-stage10", plaintext, plaintext.Length, ct, ct.Length);
            Assert.True(ctLen > 0);

            var ptOut = new byte[4096];
            var ptLen = IntoChatNetInterop.DecryptMlsMessage(bob, "space-stage10", ct.AsSpan(0, ctLen), ctLen, ptOut, ptOut.Length);
            _decryptedMlsMessage = Encoding.UTF8.GetString(ptOut, 0, ptLen);

            _secretA = new byte[32];
            _secretB = new byte[32];
            Assert.Equal(32, IntoChatNetInterop.ExportMlsSecret(alice, "space-stage10", "intochat-sframe-v1:1", 32, _secretA));
            Assert.Equal(32, IntoChatNetInterop.ExportMlsSecret(bob, "space-stage10", "intochat-sframe-v1:1", 32, _secretB));
        }
        finally
        {
            IntoChatNetInterop.FreeMlsClient(alice);
            IntoChatNetInterop.FreeMlsClient(bob);
        }

        _originalBlob = Encoding.UTF8.GetBytes("intochat-iroh-blobs-blake3-verified-payload");
        var hashHex = _nodeA!.PutBlob(_originalBlob);
        Assert.Equal(64, hashHex.Length);
        _fetchedBlob = _nodeB!.FetchBlob(_nodeA.BoundEndpointAddr, hashHex);
    }

    [Then("both peers decrypt the E2EE message, export identical 32-byte secrets, and verify the blob bytes")]
    public void ThenOpenMlsAndBlobVerified()
    {
        Assert.Equal("hello-openmls-rfc9420", _decryptedMlsMessage);
        Assert.Equal(_secretA, _secretB);
        Assert.Equal(_originalBlob, _fetchedBlob);
    }

    public void Dispose()
    {
        _meterListener?.Dispose();
        _nodeA?.Dispose();
        _nodeB?.Dispose();
        _trustA?.Dispose();
        _trustB?.Dispose();
    }

    private sealed class NoOpEgress : IEgress
    {
        public HttpClient Client(string name) => throw new NotSupportedException("Direct Iroh QUIC path should not hit HTTP egress.");
    }
}
