using System.Text.Json;
using IntoChat.Mesh.Sync;
using IntoChat.OS.Contracts.Release;

namespace IntoChat.OS.Tests.Unit.Platform;

// The frozen cloud seam (T6): the OS release manifest and the multi-device sync contracts must serialize with the
// camelCase names the cloud release workflow reads through jq and the cloud sync module will bind to.
public sealed class ReleaseCloudSeamFacts
{
    [Fact]
    public void ReleaseManifestJsonUsesTheCamelCaseNamesCloudReads()
    {
        var manifest = new ReleaseManifest(
            Version: "0.42.0",
            OsImage: "ghcr.io/intochat/os@sha256:os",
            SandboxImage: "ghcr.io/intochat/sandbox@sha256:sandbox",
            DevBoxImage: "ghcr.io/intochat/devbox@sha256:devbox",
            DevSlotImage: "ghcr.io/intochat/devbox@sha256:devbox",
            Commit: "abc123",
            Channel: "stable");

        var json = manifest.ToJson();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal("0.42.0", root.GetProperty("version").GetString());
        Assert.Equal("ghcr.io/intochat/os@sha256:os", root.GetProperty("osImage").GetString());
        Assert.Equal("ghcr.io/intochat/sandbox@sha256:sandbox", root.GetProperty("sandboxImage").GetString());
        Assert.Equal("ghcr.io/intochat/devbox@sha256:devbox", root.GetProperty("devBoxImage").GetString());
        Assert.Equal("abc123", root.GetProperty("commit").GetString());
        Assert.Equal("stable", root.GetProperty("channel").GetString());
        Assert.Equal("ghcr.io/intochat/devbox@sha256:devbox", root.GetProperty("devSlotImage").GetString());
    }

    [Fact]
    public void ReleaseManifestBindsAManifestWrittenByTheCloudContainerWorkflow()
    {
        const string cloudWritten = """
            {
              "version": "0.42.0",
              "commit": "abc123",
              "osImage": "ghcr.io/intochat/os@sha256:os",
              "sandboxImage": "ghcr.io/intochat/sandbox@sha256:sandbox",
              "devBoxImage": "ghcr.io/intochat/devbox@sha256:devbox",
              "devSlotImage": "ghcr.io/intochat/devbox@sha256:devbox"
            }
            """;

        var manifest = ReleaseManifest.FromJson(cloudWritten);
        Assert.NotNull(manifest);
        Assert.Equal("0.42.0", manifest.Version);
        Assert.Equal("ghcr.io/intochat/os@sha256:os", manifest.OsImage);
        Assert.Equal("ghcr.io/intochat/sandbox@sha256:sandbox", manifest.SandboxImage);
        Assert.Equal("ghcr.io/intochat/devbox@sha256:devbox", manifest.DevBoxImage);
        Assert.Equal("abc123", manifest.Commit);
    }

    [Fact]
    public void SyncReplicaSeamExposesManifestPushPullAndContentAddressedEnvelopes()
    {
        var contract = typeof(ISyncReplica);
        Assert.True(contract.IsInterface);
        Assert.NotNull(contract.GetMethod("ManifestAsync"));
        Assert.NotNull(contract.GetMethod("PushAsync"));
        Assert.NotNull(contract.GetMethod("PullAsync"));

        var envelope = new SyncEnvelope(
            CasHash: "sha256:abc",
            Kind: "memory-snapshot",
            ParentCommitCid: "sha256:parent",
            Ciphertext: [1, 2, 3],
            KeyId: "brain-owner-v1",
            Hlc: 7);
        var json = JsonSerializer.Serialize(envelope, MeshSyncJson.Default.SyncEnvelope);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal("sha256:abc", root.GetProperty("casHash").GetString());
        Assert.Equal("memory-snapshot", root.GetProperty("kind").GetString());
        Assert.Equal("sha256:parent", root.GetProperty("parentCommitCid").GetString());
        Assert.Equal("brain-owner-v1", root.GetProperty("keyId").GetString());
        Assert.Equal(7, root.GetProperty("hlc").GetInt64());
    }
}
