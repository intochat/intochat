using System.Security.Cryptography;
using System.Text;
using IntoChat.Software.Mesh.Runtime.Mesh.Blobs;
using IntoChat.Software.Mesh.Runtime.Mesh.Mls;
using Xunit;

namespace IntoChat.Tests.Unit.Mesh;

public sealed class Stage11MultiDeviceSyncAndE2eeSpacesFacts : IDisposable
{
    private readonly MlsGroupService _mls = new();
    private readonly ZeroKnowledgeMailboxClient _mailbox = new();
    private readonly IrohBlobPeerModelSource _blobSource = new();

    [Fact]
    public void ZeroKnowledgeOfflineMailboxStoresAndDrainsOpaqueMlsCiphertextDeltas()
    {
        const string groupId = "personal:owner";
        _ = _mls.EnsureGroup("device-a", groupId);
        var kp = _mls.CreateKeyPackage("device-b");
        var invite = _mls.AddMember("device-a", groupId, kp);
        Assert.True(invite.NewEpoch >= 1);
        Assert.NotEmpty(invite.WelcomeBytes);

        var ciphertext = Encoding.UTF8.GetBytes($"mls-ciphertext-epoch-{invite.NewEpoch}");
        _ = _mailbox.AppendCiphertext(groupId, "delta-sync", "device-a", ciphertext);

        var drained = _mailbox.PullAfter(groupId, 0);
        Assert.Single(drained);
        Assert.Equal(ciphertext, drained[0].MlsCiphertext);
    }

    [Fact]
    public async Task LanP2pIrohBlobsTransfersVerifiedModelArtifactWithExactSha256()
    {
        var ct = TestContext.Current.CancellationToken;
        var payload = Encoding.UTF8.GetBytes("IntoChat Stage 11 LAN P2P iroh-blobs verified model shard payload!");
        var expectedSha256 = Convert.ToHexStringLower(SHA256.HashData(payload));
        _blobSource.AdvertiseVerifiedBlob(expectedSha256, "lan-peer-desktop", payload);

        var match = await _blobSource.TryFindLanPeerWithHashAsync(expectedSha256, ct);
        Assert.NotNull(match);

        var downloaded = await _blobSource.FetchVerifiedBlobAsync(match, expectedSha256, null, ct);
        Assert.NotNull(downloaded);
        Assert.Equal(expectedSha256, Convert.ToHexStringLower(SHA256.HashData(downloaded)));
    }

    [Fact]
    public void RevokingRoomSafeAiCryptographicallyEvictsAiLeafAndRotatesMlsSecret()
    {
        const string groupId = "space:core";
        _ = _mls.EnsureGroup("owner", groupId);

        var aiKp = _mls.CreateKeyPackage("ai-leaf:ino");
        var admit = _mls.AddMember("owner", groupId, aiKp);
        var secretAfterAdmit = _mls.ExportSecret("owner", groupId, "intochat-space-key", 32);

        _ = _mls.RemoveMember("owner", groupId, "ai-leaf:ino", out var evictEpoch);
        var secretAfterEvict = _mls.ExportSecret("owner", groupId, "intochat-space-key", 32);

        Assert.True(admit.NewEpoch >= 1);
        Assert.True(evictEpoch > admit.NewEpoch);
        Assert.Equal(32, secretAfterAdmit.Length);
        Assert.Equal(32, secretAfterEvict.Length);
        Assert.NotEqual(secretAfterAdmit, secretAfterEvict);
    }

    public void Dispose()
    {
        _blobSource.Dispose();
        _mls.Dispose();
    }
}
