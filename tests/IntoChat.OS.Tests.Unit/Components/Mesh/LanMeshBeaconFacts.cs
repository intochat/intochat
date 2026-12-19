using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Components.Mesh;

public sealed class LanMeshBeaconFacts
{
    [Fact]
    public async Task TwoBeaconsOnSameUdpPort_DiscoverEachOtherOverRealUdp()
    {
        var port = 43900 + Random.Shared.Next(1, 500);
        var optsA = new MeshOptions { EnableLanDiscovery = true, LanDiscoveryPort = port, MeshPort = 7443 };
        var optsB = new MeshOptions { EnableLanDiscovery = true, LanDiscoveryPort = port, MeshPort = 7444 };

        await using var beaconA = new LanMeshBeacon(optsA, localBrainId: "desktop-brain-a");
        await using var beaconB = new LanMeshBeacon(optsB, localBrainId: "laptop-brain-b");

        var ct = TestContext.Current.CancellationToken;
        await beaconA.StartAsync(ct);
        await beaconB.StartAsync(ct);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        IReadOnlyList<LanPeerInfo> peersSeenByB = [];
        while (DateTimeOffset.UtcNow < deadline)
        {
            peersSeenByB = beaconB.GetActivePeers();
            if (peersSeenByB.Any(p => p.BrainId == "desktop-brain-a"))
            {
                break;
            }
            await Task.Delay(100, ct);
        }

        var discovered = Assert.Single(peersSeenByB, p => p.BrainId == "desktop-brain-a");
        Assert.Equal(7443, discovered.MeshPort);
        Assert.False(string.IsNullOrWhiteSpace(discovered.Address));
    }
}
