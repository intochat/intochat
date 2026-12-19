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
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Tests.Unit.Components.Mesh;

/// <summary>
/// Property-based (<c>CsCheck</c>) and cryptographic adversarial verification for the Sovereign Mesh control &amp; data plane
/// (#907, #910, #911, #912, #914, #918):
/// <list type="number">
/// <item>Fuzzed <see cref="MeshHttpEndpoints.DecodeGrantHeader"/>, <see cref="ShardCid.TryParse"/>, and <see cref="SovereignPeerInviteUri.TryDecodeAndVerify"/> never throw unhandled exceptions.</item>
/// <item>Random bit-flips in <see cref="ZeroKnowledgeShardSealer"/> ciphertext or wrong shard indices/brainIds fail closed 100% of the time.</item>
/// <item>Tampered signatures or key-substitution attacks on <see cref="SovereignPeerInviteUri"/> fail closed, while valid cards round-trip and render SVG QR codes.</item>
/// <item><see cref="BlindMeshRelay"/> forwards opaque ciphertext by rotating blinded tokens, and <see cref="SovereignMeshHosting.WithSovereignMesh"/> configures Aspire zero-sidecar <c>:7443</c> environment keys.</item>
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
    public void SovereignPeerInviteUriVerifiesP256SignatureRendersQrSvgAndRejectsTamperedKeys()
    {
        using var aliceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var attackerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var aliceWgPubBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        var card = new SovereignPeerCard(
            BrainId: "brain-alice-sovereign",
            DisplayName: "Alice Sovereign Laptop",
            PeerSigningSpkiBase64: Convert.ToBase64String(aliceKey.ExportSubjectPublicKeyInfo()),
            WireGuardCurve25519PublicKeyBase64: aliceWgPubBase64,
            EndpointHints: ["[fd7a:6963:1122:3344:5566:7788:99aa:bbcc]:7443", "192.168.1.42:51820"],
            RosenpassClassicMcEliecePubKeyHash: "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            IssuedAtUtc: new DateTimeOffset(2026, 12, 13, 8, 30, 0, TimeSpan.Zero));

        var uri = SovereignPeerInviteUri.Encode(card, aliceKey);
        Assert.StartsWith(SovereignPeerInviteUri.SchemePrefix, uri, StringComparison.Ordinal);

        var verified = SovereignPeerInviteUri.DecodeAndVerify(uri);
        Assert.Equal("brain-alice-sovereign", verified.BrainId);
        Assert.Equal(aliceWgPubBase64, verified.WireGuardCurve25519PublicKeyBase64);

        var svg = SovereignPeerInviteUri.RenderQrSvg(uri);
        Assert.Contains("<svg", svg, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<CryptographicException>(() => SovereignPeerInviteUri.Encode(card, attackerKey));

        var chars = uri.ToCharArray();
        var idx = SovereignPeerInviteUri.SchemePrefix.Length + 12;
        chars[idx] = chars[idx] == 'A' ? 'B' : 'A';
        var tamperedUri = new string(chars);
        Assert.False(SovereignPeerInviteUri.TryDecodeAndVerify(tamperedUri, out _));
    }

    [Fact]
    public void BlindMeshRelayForwardsOpaqueCiphertextByRotatingRendezvousTokens()
    {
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
}
