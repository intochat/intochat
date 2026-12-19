using System.Security.Cryptography;
using System.Text;
using IntoChat.Mesh.Domain;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Decentralized;

public sealed class StageBTransportTreeKemFacts
{
    [Fact]
    public void QuicMeshTransport_NegotiatesQuicDirectWhenBothPeersSupportQuic()
    {
        var transport = new QuicMeshTransport(() => true);
        var capabilities = transport.ProbeCapabilities(remoteQuicSupported: true, directReachable: true);

        var endpoint = transport.NegotiateEndpoint("peer-a.mesh.local", capabilities, "relay.intochat.net");

        Assert.Equal(MeshTransportKind.QuicDirect, endpoint.TransportKind);
        Assert.Equal("peer-a.mesh.local", endpoint.Host);
        Assert.Equal(7443, endpoint.Port);
        Assert.Equal(QuicMeshTransport.QuicAlpnProtocol, endpoint.AlpnProtocol);
        Assert.False(endpoint.UsedFallback);
    }

    [Fact]
    public void QuicMeshTransport_FallsBackToTls13MtlsOnPort7443WhenQuicUnsupportedOrHandshakeFails()
    {
        var unsupportedTransport = new QuicMeshTransport(() => false);
        var capabilities = unsupportedTransport.ProbeCapabilities(remoteQuicSupported: true, directReachable: true);
        var fallbackByCapability = unsupportedTransport.NegotiateEndpoint("peer-b.mesh.local", capabilities);

        Assert.Equal(MeshTransportKind.Tls13Mtls, fallbackByCapability.TransportKind);
        Assert.Equal(7443, fallbackByCapability.Port);
        Assert.Equal(QuicMeshTransport.Tls13AlpnProtocol, fallbackByCapability.AlpnProtocol);
        Assert.True(fallbackByCapability.UsedFallback);

        var supportedTransport = new QuicMeshTransport(() => true);
        var fallbackByHandshake = supportedTransport.NegotiateWithLiveFallback(
            "peer-b.mesh.local",
            remoteQuicSupported: true,
            directReachable: true,
            quicHandshakeSucceeded: false);

        Assert.Equal(MeshTransportKind.Tls13Mtls, fallbackByHandshake.TransportKind);
        Assert.Equal(7443, fallbackByHandshake.Port);
        Assert.True(fallbackByHandshake.UsedFallback);
        Assert.Equal("quic-handshake-failed-mtls-fallback", fallbackByHandshake.Reason);
    }

    [Fact]
    public void QuicMeshTransport_FallsBackToBlindRelayWhenDirectUnreachable()
    {
        var transport = new QuicMeshTransport(() => true);
        var capabilities = transport.ProbeCapabilities(remoteQuicSupported: true, directReachable: false, relayAvailable: true);

        var endpoint = transport.NegotiateEndpoint("peer-c.mesh.local", capabilities, "relay.intochat.net", 7443);

        Assert.Equal(MeshTransportKind.BlindRelay, endpoint.TransportKind);
        Assert.Equal("relay.intochat.net", endpoint.Host);
        Assert.Equal(7443, endpoint.Port);
        Assert.True(endpoint.UsedFallback);
    }

    [Fact]
    public void TreeKemSharedSpaceCoordinator_AddMemberAdvancesEpochAndAllowsSealedCommunication()
    {
        var coordinator = new TreeKemSharedSpaceCoordinator("space-alpha", "alice");
        Assert.Equal(0, coordinator.Epoch);

        var update = coordinator.AddMember("bob");
        Assert.Equal(1, coordinator.Epoch);
        Assert.Equal(1, update.Epoch);
        Assert.Equal(["alice", "bob"], update.ActiveMembers);

        var plaintext = Encoding.UTF8.GetBytes("hello-treekem-epoch-1");
        var sealedMsg = coordinator.SealGroupMessage("alice", plaintext);
        var opened = coordinator.OpenGroupMessage("bob", sealedMsg);

        Assert.Equal(plaintext, opened);
    }

    [Fact]
    public void TreeKemSharedSpaceCoordinator_RemoveMemberEnforcesForwardSecrecyAgainstOldEpochSecret()
    {
        var coordinator = new TreeKemSharedSpaceCoordinator("space-beta", "alice");
        coordinator.AddMember("bob");
        coordinator.AddMember("charlie");

        var bobOldEpochSecret = coordinator.ExportEpochSecretForMember("bob");
        var epochBeforeRemoval = coordinator.Epoch;

        var removalUpdate = coordinator.RemoveMember("bob");
        Assert.Equal(epochBeforeRemoval + 1, coordinator.Epoch);
        Assert.Equal(coordinator.Epoch, removalUpdate.Epoch);
        Assert.DoesNotContain("bob", coordinator.ActiveMembers);

        var futurePlaintext = Encoding.UTF8.GetBytes("post-removal-secret-message");
        var futureSealed = coordinator.SealGroupMessage("alice", futurePlaintext);

        Assert.Equal(futurePlaintext, coordinator.OpenGroupMessage("charlie", futureSealed));
        Assert.Throws<UnauthorizedAccessException>(() => coordinator.OpenGroupMessage("bob", futureSealed));
        Assert.Throws<UnauthorizedAccessException>(() => coordinator.ExportEpochSecretForMember("bob"));
        Assert.ThrowsAny<CryptographicException>(() =>
            TreeKemSharedSpaceCoordinator.OpenGroupMessageWithEpochSecret(bobOldEpochSecret, futureSealed));
    }

    [Fact]
    public void TreeKemSharedSpaceCoordinator_UsesFresh12ByteCsprngNoncePerSealedMessage()
    {
        var coordinator = new TreeKemSharedSpaceCoordinator("space-gamma", "alice");
        var payload = Encoding.UTF8.GetBytes("identical-payload");

        var first = coordinator.SealGroupMessage("alice", payload);
        var second = coordinator.SealGroupMessage("alice", payload);

        Assert.Equal(12, first.Nonce.Length);
        Assert.Equal(12, second.Nonce.Length);
        Assert.NotEqual(first.Nonce, second.Nonce);
        Assert.NotEqual(first.Ciphertext, second.Ciphertext);
    }
}
