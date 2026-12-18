using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Packages;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Packages;

public sealed class KnowledgeBundleFacts
{
    [Fact]
    public void Pack_blocks_vault_or_pii_tokens_fail_closed()
    {
        var service = new KnowledgeBundleService();
        var chunks = new[]
        {
            new KnowledgeBundleChunk("c1", "Credentials", "Never ship pinvault://secret/key in a bundle", ""),
        };

        var (succeeded, archiveBytes, _, error) = service.Pack("acme.docs", "1.0.0", "docs", chunks);
        Assert.False(succeeded);
        Assert.Null(archiveBytes);
        Assert.Contains("Vault/PII", error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Install_and_uninstall_purges_provenance_without_touching_user_memories()
    {
        var index = new KnowledgeBundleProvenanceIndex();
        index.AddItem("user:note-1", "My personal meeting notes", provenanceTag: null, isUserAuthored: true);

        var service = new KnowledgeBundleService(provenanceIndex: index);
        var chunks = new[]
        {
            new KnowledgeBundleChunk("c1", "Architecture", "IntoChat uses a four-plane settings model.", ""),
            new KnowledgeBundleChunk("c2", "Security", "Secrets stay in Plane 4 custody.", ""),
        };

        var (packed, archiveBytes, manifest, packError) = service.Pack("acme.arch-kb", "1.0.0", "arch", chunks);
        Assert.True(packed, packError);
        Assert.NotNull(archiveBytes);
        Assert.Equal("package:acme.arch-kb@1.0.0", manifest!.ProvenanceTag);

        var install = service.Install(archiveBytes!, "brain-1");
        Assert.True(install.Succeeded, install.Error);
        Assert.Equal(2, install.IngestedChunks);
        Assert.Equal(3, install.VfsPaths.Length);
        Assert.Equal(3, index.ListAll().Count);

        var uninstall = service.Uninstall("acme.arch-kb", "1.0.0");
        Assert.True(uninstall.Succeeded);
        Assert.Equal(2, uninstall.RemovedChunks);
        Assert.Equal(3, uninstall.RemovedVfsPaths);

        var remaining = index.ListAll();
        Assert.Single(remaining);
        Assert.Equal("user:note-1", remaining[0].ItemId);
        Assert.True(remaining[0].IsUserAuthored);
    }
}
