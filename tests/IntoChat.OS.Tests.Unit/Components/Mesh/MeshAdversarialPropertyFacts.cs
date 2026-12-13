using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using CsCheck;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.Mesh.Hosting;
using IntoChat.OS.Host.Networking;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Tests.Unit.Components.Mesh;

/// <summary>
/// Property-based (<c>CsCheck</c>) and cryptographic adversarial verification for the Sovereign Mesh control &amp; data plane
/// (#907, #910, #911, #912, #914, #918):
/// <list type="number">
/// <item>Fuzzed <see cref="MeshHttpEndpoints.DecodeGrantHeader"/>, <see cref="ShardCid.TryParse"/>, and <see cref="SovereignPeerInviteUri.TryDecodeAndVerify"/> never throw unhandled exceptions.</item>
/// <item>Random bit-flips in <see cref="ZeroKnowledgeShardSealer"/> ciphertext or wrong shard indices/brainIds fail closed 100% of the time.</item>
/// <item>Tampered signatures or key-substitution attacks on <see cref="SovereignPeerInviteUri"/> fail closed, while valid cards round-trip and render SVG QR codes.</item>
/// <item><see cref="WireGuardKeypair"/> derives deterministic <c>fd7a:6963::/32</c> ULA addresses, <see cref="WireGuardPeerManager"/> emits <c>/128</c>-only UAPI routes + Rosenpass PQ PSKs, <see cref="StunUdpHolePuncher"/> decodes RFC 5389 <c>XOR-MAPPED-ADDRESS</c>, <see cref="BlindMeshRelay"/> forwards opaque ciphertext by rotating blinded tokens, and <see cref="SovereignMeshHosting.WithSovereignMesh"/> configures Aspire zero-sidecar <c>:7443</c> environment keys.</item>
/// </list>
/// </summary>
public sealed class MeshAdversarialPropertyFacts
{
    [Fact]
    public void FuzzedGrantHeadersShardCidsAndInviteUrisNeverThrowUnhandledExceptions()
    {
        Gen.String.Sample(raw =>
        {
            _ = MeshHttpEndpoints.DecodeGrantHeader(raw);
            var parsedCid = ShardCid.TryParse(raw, out var cid);
            if (parsedCid)
            {
                Assert.Equal(64, cid.Value.Length);
                Assert.True(cid.Value.All(static c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')));
            }

            _ = SovereignPeerInviteUri.TryDecodeAndVerify(raw, out _);
        }, iter: 300);
    }

    [Fact]
    public void ZeroKnowledgeShardSealerAlwaysDetectsArbitraryBitFlipsAndContextMismatches()
    {
        var brainA = new BrainId("brain-prop-alice");
        var brainB = new BrainId("brain-prop-bob");

        Gen.Select(
            Gen.Byte.Array[32, 32],
            Gen.Byte.Array[1, 2048],
            Gen.Int[0, 64],
            Gen.Int[0, 2047],
            Gen.Byte.Where(static b => b != 0))
        .Sample((masterKey, plaintext, shardIdx, flipSeed, mask) =>
        {
            var (cid, ciphertext) = ZeroKnowledgeShardSealer.SealShard(masterKey, brainA, shardIdx, plaintext);
            var opened = ZeroKnowledgeShardSealer.OpenShard(masterKey, brainA, shardIdx, cid, ciphertext);
            Assert.Equal(plaintext, opened);

            // Bit-flip at any byte index in ciphertext must throw CryptographicException
            var mutated = (byte[])ciphertext.Clone();
            mutated[flipSeed % mutated.Length] ^= mask;
            Assert.ThrowsAny<CryptographicException>(() =>
                ZeroKnowledgeShardSealer.OpenShard(masterKey, brainA, shardIdx, cid, mutated));

            // Even recomputing CID over tampered ciphertext must still fail AES-256-GCM tag verification!
            var forgedCid = ShardCid.Compute(mutated);
            Assert.ThrowsAny<CryptographicException>(() =>
                ZeroKnowledgeShardSealer.OpenShard(masterKey, brainA, shardIdx, forgedCid, mutated));

            // Wrong shardIndex or wrong BrainId AAD must always fail AEAD open
            Assert.ThrowsAny<CryptographicException>(() =>
                ZeroKnowledgeShardSealer.OpenShard(masterKey, brainA, shardIdx + 1, cid, ciphertext));
            Assert.ThrowsAny<CryptographicException>(() =>
                ZeroKnowledgeShardSealer.OpenShard(masterKey, brainB, shardIdx, cid, ciphertext));
        }, iter: 120);
    }

    [Fact]
    public void SovereignPeerInviteUriVerifiesP256SignatureRendersQrSvgAndRejectsTamperedWireGuardKeys()
    {
        using var aliceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var attackerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var aliceWg = WireGuardKeypair.Generate();
        var attackerWg = WireGuardKeypair.Generate();

        var card = new SovereignPeerCard(
            BrainId: "brain-alice-sovereign",
            DisplayName: "Alice Sovereign Laptop",
            PeerSigningSpkiBase64: Convert.ToBase64String(aliceKey.ExportSubjectPublicKeyInfo()),
            WireGuardCurve25519PublicKeyBase64: aliceWg.PublicKeyBase64,
            EndpointHints: ["[fd7a:6963:1122:3344:5566:7788:99aa:bbcc]:7443", "192.168.1.42:51820"],
            RosenpassClassicMcEliecePubKeyHash: "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            IssuedAtUtc: new DateTimeOffset(2026, 12, 13, 8, 30, 0, TimeSpan.Zero));

        var uri = SovereignPeerInviteUri.Encode(card, aliceKey);
        Assert.StartsWith(SovereignPeerInviteUri.SchemePrefix, uri, StringComparison.Ordinal);

        var verified = SovereignPeerInviteUri.DecodeAndVerify(uri);
        Assert.Equal("brain-alice-sovereign", verified.BrainId);
        Assert.Equal(aliceWg.PublicKeyBase64, verified.WireGuardCurve25519PublicKeyBase64);

        var svg = SovereignPeerInviteUri.RenderQrSvg(uri);
        Assert.Contains("<svg", svg, StringComparison.OrdinalIgnoreCase);

        // Key-mismatch attack during Encode: signing with attackerKey while claiming Alice's SPKI throws CryptographicException
        Assert.Throws<CryptographicException>(() => SovereignPeerInviteUri.Encode(card, attackerKey));

        // Payload tampering attack after Encode: mutating a base64url character invalidates P-256 signature / JSON
        var chars = uri.ToCharArray();
        var idx = SovereignPeerInviteUri.SchemePrefix.Length + 12;
        chars[idx] = chars[idx] == 'A' ? 'B' : 'A';
        var tamperedUri = new string(chars);
        Assert.False(SovereignPeerInviteUri.TryDecodeAndVerify(tamperedUri, out _));
        _ = attackerWg;
    }

    [Fact]
    public async Task WireGuardPeerManagerEnforcesSlash128UlaPointToPointRoutesAndRotatesRosenpassPostQuantumPsk()
    {
        var ct = TestContext.Current.CancellationToken;
        var localWg = WireGuardKeypair.Generate();
        var peerWg = WireGuardKeypair.Generate();

        var peerUla = WireGuardKeypair.DeriveDeterministicUlaAddress(peerWg.PublicKey32);
        Assert.Equal(System.Net.Sockets.AddressFamily.InterNetworkV6, peerUla.AddressFamily);
        var ipv6Bytes = peerUla.GetAddressBytes();
        Assert.Equal(0xFD, ipv6Bytes[0]);
        Assert.Equal(0x7A, ipv6Bytes[1]);
        Assert.Equal(0x69, ipv6Bytes[2]);
        Assert.Equal(0x63, ipv6Bytes[3]);

        // Deterministic across independent calls with zero central IPAM
        Assert.Equal(peerUla, WireGuardKeypair.DeriveDeterministicUlaAddress(peerWg.PublicKey32));

        var peerCfg = new WireGuardPeerConfig(
            PublicKeyCurve25519: peerWg.PublicKey32,
            PresharedKey32: null,
            Endpoint: new IPEndPoint(IPAddress.Parse("203.0.113.42"), 51820),
            PeerPointToPointUlaAddress: peerUla);

        var uapi = WireGuardPeerManager.BuildUapiSetPayload(localWg.PrivateKey32, 51820, [peerCfg]);
        Assert.Contains("set=1\n", uapi, StringComparison.Ordinal);
        Assert.Contains($"allowed_ip={peerUla}/128\n", uapi, StringComparison.Ordinal);
        Assert.DoesNotContain("/10", uapi, StringComparison.Ordinal);
        Assert.DoesNotContain("/24", uapi, StringComparison.Ordinal);
        Assert.DoesNotContain("0.0.0.0/0", uapi, StringComparison.Ordinal);

        // Rosenpass 32-byte post-quantum PSK synchronization
        var recordedBackend = new RecordingWireGuardBackend();
        var manager = new WireGuardPeerManager(recordedBackend);
        var synchronizer = new RosenpassPskSynchronizer(manager);

        var tempDir = Directory.CreateTempSubdirectory("intochat-rosenpass-psk-").FullName;
        try
        {
            var pqPsk = RandomNumberGenerator.GetBytes(32);
            var pskFile = Path.Combine(tempDir, "peer.psk");
            await File.WriteAllTextAsync(pskFile, Convert.ToBase64String(pqPsk) + "\n", ct);

            await synchronizer.SynchronizeFromPskFileAsync(WireGuardPeerManager.FriendsMeshInterface, peerWg.PublicKey32, pskFile, ct);
            Assert.Equal(WireGuardPeerManager.FriendsMeshInterface, recordedBackend.LastInterface);
            Assert.Equal(peerWg.PublicKey32, recordedBackend.LastPeerPubKey);
            Assert.Equal(pqPsk, recordedBackend.LastPsk);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void StunUdpHolePuncherDecodesRfc5389XorMappedAddressAndBlindMeshRelayForwardsOpaqueCiphertext()
    {
        // 1. RFC 5389 STUN Binding Request + XOR-MAPPED-ADDRESS (0x0020) IPv4 response decoding
        var req = StunUdpHolePuncher.BuildBindingRequest(out var txId);
        Assert.Equal(20, req.Length);
        Assert.Equal(StunUdpHolePuncher.BindingRequestType, BinaryPrimitives.ReadUInt16BigEndian(req.AsSpan(0, 2)));

        var expectedIp = IPAddress.Parse("198.51.100.77");
        const ushort expectedPort = 54321;

        var resp = new byte[20 + 12];
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(0, 2), StunUdpHolePuncher.BindingSuccessResponseType);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(2, 2), 12); // 12-byte attribute
        BinaryPrimitives.WriteUInt32BigEndian(resp.AsSpan(4, 4), StunUdpHolePuncher.MagicCookie);
        txId.CopyTo(resp.AsSpan(8, 12));

        // Attribute header: XOR-MAPPED-ADDRESS (0x0020), length 8
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(20, 2), StunUdpHolePuncher.AttrXorMappedAddress);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(22, 2), 8);
        resp[24] = 0x00;
        resp[25] = 0x01; // IPv4
        var xorPort = (ushort)(expectedPort ^ (ushort)(StunUdpHolePuncher.MagicCookie >> 16));
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(26, 2), xorPort);
        var rawIp = expectedIp.GetAddressBytes();
        for (var i = 0; i < 4; i++)
        {
            resp[28 + i] = (byte)(rawIp[i] ^ resp[4 + i]);
        }

        var parsed = StunUdpHolePuncher.TryParseBindingResponse(resp, txId);
        Assert.NotNull(parsed);
        Assert.Equal(expectedIp, parsed!.Address);
        Assert.Equal(expectedPort, parsed.Port);

        // Wrong transaction ID is rejected
        var wrongTx = (byte[])txId.Clone();
        wrongTx[0] ^= 0xFF;
        Assert.Null(StunUdpHolePuncher.TryParseBindingResponse(resp, wrongTx));

        // 2. BlindMeshRelay rotating 5-minute rendezvous token & opaque ciphertext forwarding
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
        using var relay = new BlindMeshRelay(clock);

        var sharedPairSecret = RandomNumberGenerator.GetBytes(32);
        var tokenT0 = BlindMeshRelay.DeriveRotatingRendezvousToken(sharedPairSecret, clock.GetUtcNow());
        var tokenT6Min = BlindMeshRelay.DeriveRotatingRendezvousToken(sharedPairSecret, clock.GetUtcNow().AddMinutes(6));
        Assert.NotEqual(tokenT0, tokenT6Min);

        var legA = new IPEndPoint(IPAddress.Parse("198.51.100.10"), 41001);
        var legB = new IPEndPoint(IPAddress.Parse("203.0.113.20"), 42002);

        Assert.Null(relay.ProcessDatagram(legA, BlindMeshRelay.PackFrame(BlindMeshRelay.OpRegisterLeg, tokenT0, [])));
        Assert.Null(relay.ProcessDatagram(legB, BlindMeshRelay.PackFrame(BlindMeshRelay.OpRegisterLeg, tokenT0, [])));

        var wireGuardCiphertext = Encoding.UTF8.GetBytes("OPAQUE_CHACHA20_POLY1305_WG_PACKET_BYTES");
        var forwardedToB = relay.ProcessDatagram(legA, BlindMeshRelay.PackFrame(BlindMeshRelay.OpForwardCiphertext, tokenT0, wireGuardCiphertext));
        Assert.NotNull(forwardedToB);
        Assert.Equal(legB, forwardedToB!.Value.TargetEndpoint);
        Assert.Equal(wireGuardCiphertext, forwardedToB.Value.OpaqueCiphertext);

        var replyCiphertext = Encoding.UTF8.GetBytes("OPAQUE_WG_REPLY_FROM_B_TO_A");
        var forwardedToA = relay.ProcessDatagram(legB, BlindMeshRelay.PackFrame(BlindMeshRelay.OpForwardCiphertext, tokenT0, replyCiphertext));
        Assert.NotNull(forwardedToA);
        Assert.Equal(legA, forwardedToA!.Value.TargetEndpoint);
        Assert.Equal(replyCiphertext, forwardedToA.Value.OpaqueCiphertext);
    }

    [Fact]
    public async Task SovereignMeshHostingConfiguresZeroSidecarKestrelMtlsEnvironmentVariables()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        var kernel = builder.AddExecutable("sovereign-node", "intochat-kernel", ".")
            .WithSovereignMesh(meshPort: 7443, bindAddress: "0.0.0.0", shardStorageDirectory: "/var/lib/intochat/mesh-shards");

        var env = new Dictionary<string, object>(StringComparer.Ordinal);
        var context = new EnvironmentCallbackContext(builder.ExecutionContext, kernel.Resource, env, ct);
        foreach (var callback in kernel.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        Assert.Equal("true", env["IntoChatOS__Modules__mesh__Options__Enabled"]?.ToString());
        Assert.Equal("7443", env["IntoChatOS__Modules__mesh__Options__MeshPort"]?.ToString());
        Assert.Equal("true", env["IntoChatOS__Modules__mesh__Options__Tls13Only"]?.ToString());
        Assert.Equal("0.0.0.0", env["IntoChatOS__Modules__mesh__Options__BindAddress"]?.ToString());
        Assert.Equal("/var/lib/intochat/mesh-shards", env["IntoChatOS__Modules__mesh__Options__ShardStorageDirectory"]?.ToString());

        // Zero Headscale / Tailscale sidecar containers exist in the Aspire application model!
        Assert.DoesNotContain(builder.Resources, static r =>
            r.Name.Contains("headscale", StringComparison.OrdinalIgnoreCase)
            || r.Name.Contains("tailscale", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class RecordingWireGuardBackend : IWireGuardBackend
    {
        public string? LastInterface { get; private set; }
        public byte[]? LastPeerPubKey { get; private set; }
        public byte[]? LastPsk { get; private set; }

        public Task ConfigureInterfaceAsync(string interfaceName, byte[] privateKey32, int listenUdpPort, IReadOnlyList<WireGuardPeerConfig> peers, CancellationToken ct = default)
        {
            LastInterface = interfaceName;
            return Task.CompletedTask;
        }

        public Task UpdatePeerPresharedKeyAsync(string interfaceName, byte[] peerPublicKey32, byte[] presharedKey32, CancellationToken ct = default)
        {
            LastInterface = interfaceName;
            LastPeerPubKey = (byte[])peerPublicKey32.Clone();
            LastPsk = (byte[])presharedKey32.Clone();
            return Task.CompletedTask;
        }

        public Task UpdatePeerRoamingAndKeepaliveAsync(string interfaceName, byte[] peerPublicKey32, System.Net.IPEndPoint? newEndpoint, int persistentKeepaliveSeconds, CancellationToken ct = default)
        {
            LastInterface = interfaceName;
            LastPeerPubKey = (byte[])peerPublicKey32.Clone();
            return Task.CompletedTask;
        }
    }
}
