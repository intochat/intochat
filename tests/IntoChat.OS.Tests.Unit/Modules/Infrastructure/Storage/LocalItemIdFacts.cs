using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Modules.LocalDisk.Tests.Unit;

public sealed class LocalItemIdFacts
{
    [Fact]
    public void RoundTripHostileRelativesAndForeignPrefixes()
    {
        var id = LocalItemId.Of("root1", "Notes/a.txt");
        var (root, relative) = LocalItemId.Read(id);
        Assert.Equal("root1", root);
        Assert.Equal("Notes/a.txt", relative);
        Assert.StartsWith("ld:", id.Value);
        Assert.DoesNotContain("Notes", id.Value);

        string[] hostile = ["../escape", "a/../../b", "/etc/passwd", "C:/Windows/win.ini", "folder//file", "folder\0file", "..", ".", "sub/../../escape"];
        foreach (var bad in hostile)
        {
            var badId = LocalItemId.Of("root1", bad);
            var error = Assert.Throws<Denied>(() => LocalItemId.Read(badId));
            Assert.Equal("denied", error.Code);
        }

        var notFound = Assert.Throws<NotFound>(() => LocalItemId.Read(new ItemId("nope")));
        Assert.Equal("not-found", notFound.Code);
    }
}

public sealed class LocalDiskRootFacts
{
    [Fact]
    public async Task RootSyntaxConfinementQuotaAndDynamicRootSupplier()
    {
        Assert.Equal(LocalDiskRoots.NeedFullPath, LocalDiskRoots.Syntax(null));
        Assert.Equal(LocalDiskRoots.NeedFullPath, LocalDiskRoots.Syntax("  "));
        Assert.Equal(LocalDiskRoots.NeedFullPath, LocalDiskRoots.Syntax("notes"));
        Assert.Equal(LocalDiskRoots.NeedFullPath, LocalDiskRoots.Syntax("folder\0path"));
        Assert.Null(LocalDiskRoots.Syntax(Path.GetTempPath()));

        using (var temp = new DigitalBrain.Testing.TempDirectory("localdisk-root-"))
        {
            var folder = PathConfinement.Normalize(temp.Path);
            Assert.Equal(folder, LocalDiskRoots.Prepare(folder));
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (windows.Length > 0)
            {
                Assert.Throws<ConfinementDenied>(() => LocalDiskRoots.Prepare(windows));
            }
        }

        await OpenWriteRefusesWritesExceedingMaxWriteBytes();
        await DynamicRootSupplierReflectsAddedAndRevokedRootsWithoutRebuildingEngine();
    }

    private static async Task OpenWriteRefusesWritesExceedingMaxWriteBytes()
    {
        using var temp = new DigitalBrain.Testing.TempDirectory("localdisk-quota-");
        var folder = PathConfinement.Normalize(temp.Path);
        var rootId = Guid.NewGuid().ToString("N");
        var storage = new ConfinedDiskStorage([new LocalRoot(rootId, folder)]);
        var targetFolder = LocalItemId.Of(rootId, "");
        var plan = new WritePlan(WriteKind.WriteFile, Source: null, TargetFolder: targetFolder, Name: "huge.bin", Conflict: ConflictPolicy.Overwrite);

        Assert.Equal(64L * 1024 * 1024, ConfinedDiskStorage.MaxWriteBytes);
        await using var writer = await storage.OpenWrite(plan, TestContext.Current.CancellationToken);
        var chunk = new byte[1024 * 1024];
        for (var i = 0; i < 64; i++)
        {
            await writer.Content.WriteAsync(chunk, TestContext.Current.CancellationToken);
        }

        await Assert.ThrowsAsync<QuotaExceeded>(async () => await writer.Content.WriteAsync(new byte[] { 1 }, TestContext.Current.CancellationToken));
        await writer.Abort(TestContext.Current.CancellationToken);
    }

    private static async Task DynamicRootSupplierReflectsAddedAndRevokedRootsWithoutRebuildingEngine()
    {
        using var first = new DigitalBrain.Testing.TempDirectory("confined-dyn-a-");
        using var second = new DigitalBrain.Testing.TempDirectory("confined-dyn-b-");
        var rootA = PathConfinement.Normalize(first.Path);
        var rootB = PathConfinement.Normalize(second.Path);
        var fileA = Path.Combine(rootA, "a.txt");
        var fileB = Path.Combine(rootB, "b.txt");
        await File.WriteAllTextAsync(fileA, "alpha", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(fileB, "beta", TestContext.Current.CancellationToken);

        var current = new List<LocalRoot> { LocalRoot.FromPath(rootA) };
        var storage = new ConfinedDiskStorage(() => [.. current], shape: ConfinedDiskShape.Windows);

        var idA = WindowsPathIdCodec.Of(fileA);
        var idB = WindowsPathIdCodec.Of(fileB);
        Assert.StartsWith("w:", idA.Value);
        Assert.Equal("a.txt", (await storage.Stat(idA, TestContext.Current.CancellationToken)).Name);
        await Assert.ThrowsAsync<Denied>(() => storage.Stat(idB, TestContext.Current.CancellationToken));

        // Add rootB dynamically without recreating the engine.
        current.Add(LocalRoot.FromPath(rootB));
        Assert.Equal("b.txt", (await storage.Stat(idB, TestContext.Current.CancellationToken)).Name);

        // Revoke rootA dynamically; existing w: ItemId is immediately Denied.
        current.RemoveAt(0);
        await Assert.ThrowsAsync<Denied>(() => storage.Stat(idA, TestContext.Current.CancellationToken));
    }
}

public sealed class LocalDiskModuleOnTestOS : DigitalBrain.Testing.ModuleOnTestOSFacts<LocalDiskModule>;
