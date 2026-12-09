using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Conformance.Storage;

namespace IntoChat.OS.Modules.LocalDisk.Tests.Integration;

public sealed class BrainWorkspaceConformance
{
    [Fact]
    public async Task WorkspaceConfinedDiskShape_FiltersHiddenSegmentsAndDeniesEscapes()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = PathConfinement.Normalize(Directory.CreateTempSubdirectory("workspace-kit").FullName);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "visible.txt"), "ok", ct);
            Directory.CreateDirectory(Path.Combine(root, ".git"));
            await File.WriteAllTextAsync(Path.Combine(root, ".git", "config"), "secret", ct);

            var operations = new InMemoryOperations();
            var shape = ConfinedDiskShape.Workspace(LocalCloudNeuron.DefaultMaxStorageBytes, WorkspaceNames.IsHiddenOrSecretSegment);
            LocalRoot[] configuredRoots = [new LocalRoot(LocalCloudNeuron.RootId, root)];
            var storage = new ConfinedDiskStorage(configuredRoots, operations, shape: shape);

            var roots = await storage.Roots(ct);
            var listed = await storage.List(roots[0].Id, new ListQuery(), ct);
            Assert.Equal(["visible.txt"], listed.Items.Select(i => i.Name));

            var denied = await Assert.ThrowsAnyAsync<StorageException>(() => storage.Stat(LocalItemId.Of(LocalCloudNeuron.RootId, "../escape"), ct));
            Assert.Equal("denied", denied.Code);
        }
        finally
        {
            TempDirectory.DeleteIfPresent(root);
        }
    }
}
