using System.Text;
using Microsoft.Extensions.DependencyInjection;
using DigitalBrain;
using IntoChat.OS.Capabilities.Storage;
using IntoChat.OS.Capabilities.Storage.Confinement;
using IntoChat.OS.Testing;
using IntoChat.OS.Testing.Conformance.Storage;
using IntoChat.CreativeStudio.Screens;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Apps.Data;
using IntoChat.OS.Apps.Tests.Unit;
using IntoChat.OS.Modules.LocalDisk;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

// The workspace-files neuron (IWorkspaceFiles, workspace.files): the brain's workspace by path for a caller of this brain,
// and the studio screens that open, save and export their documents through it as a declared slot.
public sealed class WorkspaceFilesFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _workspace = PathConfinement.Normalize(Directory.CreateTempSubdirectory("workspace-files-").FullName);

    [Fact]
    public async Task ThePersonOfTheBrainWritesReadsListsAndFindsFilesByPath()
    {
        Directory.CreateDirectory(Path.Combine(_workspace, "reports"));
        await using var os = Host("alice");
        using var person = os.Edge.Enter(os.Edge.Person("alice", "alice", new BrainId("alice")));
        var files = os.Get<IWorkspaceFiles>(WorkspaceFilesDefaults.Id(new BrainId("alice")));

        var written = await files.Write("/work/reports/q4.csv", "Stage,Amount\nWon,10\n"u8.ToArray());

        Assert.Equal(new WorkspaceFile("/work/reports/q4.csv", "q4.csv", false, 20, written.Modified), written);
        Assert.Equal("Stage,Amount\nWon,10\n", await File.ReadAllTextAsync(Path.Combine(_workspace, "reports", "q4.csv"), Ct));
        Assert.Equal("Stage,Amount\nWon,10\n", Encoding.UTF8.GetString((await files.Read("reports/q4.csv"))!));
        Assert.Equal("/work/reports/q4.csv", Assert.Single(await files.List("reports")).Path);
        Assert.Contains(await files.List(""), file => file is { Path: "/work/reports", IsFolder: true });
        Assert.Equal("q4.csv", (await files.Find("/work/reports/q4.csv"))?.Name);
        Assert.Null(await files.Find("reports/q5.csv"));
        Assert.Null(await files.Read("reports/q5.csv"));
        Assert.Empty(await files.List("no-such-folder"));
    }

    [Fact]
    public async Task APathOutsideTheWorkspaceAndAWriteLargerThanACallAreRefused()
    {
        await using var os = Host("alice");
        using var person = os.Edge.Enter(os.Edge.Person("alice", "alice", new BrainId("alice")));
        var files = os.Get<IWorkspaceFiles>(WorkspaceFilesDefaults.Id(new BrainId("alice")));

        await Assert.ThrowsAnyAsync<ArgumentException>(() => files.Read("/local/secret.txt"));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => files.Write("../outside.txt", [1]));
        // A write carries its bytes as a call argument: the runtime refuses one larger than a call takes.
        await Assert.ThrowsAnyAsync<IntoChat.OS.Invocation.BindingException>(() => files.Write("big.bin", new byte[2 * 1024 * 1024]));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_workspace));
    }

    [Fact]
    public async Task ACallWithNoCallerOrFromAnotherBrainIsRefused()
    {
        await using var os = Host("alice");
        var files = os.Get<IWorkspaceFiles>(WorkspaceFilesDefaults.Id(new BrainId("alice")));

        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => files.List(""));
        using (os.Edge.Enter(os.Edge.Person("mallory", "mallory", new BrainId("mallory"))))
        {
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => files.Read("notes.txt"));
            await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => files.Write("notes.txt", [1]));
        }
        Assert.Empty(Directory.EnumerateFileSystemEntries(_workspace));
    }

    [Fact]
    public async Task MarkdrawSavesAndExportsToTheWorkspaceAndOpensWhatIsThere()
    {
        Directory.CreateDirectory(Path.Combine(_workspace, "diagrams"));
        await using var os = Host("local");
        var markdraw = await os.Install<MarkdrawApp>();

        await markdraw.Request("open", new MarkdrawOpen("/work/architecture.markdraw"));
        await markdraw.Request("save", new MarkdrawSave("/work/architecture.markdraw"));
        Assert.StartsWith("Saved /work/architecture.markdraw to the workspace", markdraw.App.State.Status, StringComparison.Ordinal);
        Assert.Equal(markdraw.App.State.Content, await File.ReadAllTextAsync(Path.Combine(_workspace, "architecture.markdraw"), Ct));

        await markdraw.Request("export", new MarkdrawExport("svg", "/work/diagrams/architecture.svg"));
        Assert.StartsWith("<svg", await File.ReadAllTextAsync(Path.Combine(_workspace, "diagrams", "architecture.svg"), Ct), StringComparison.Ordinal);
        Assert.Contains("/work/diagrams/architecture.svg", markdraw.App.State.WorkspaceDrawings);

        // A folder that is not there is auto-created when exporting.
        await markdraw.Request("export", new MarkdrawExport("excalidraw", "/work/missing/architecture.excalidraw"));
        Assert.True(File.Exists(Path.Combine(_workspace, "missing", "architecture.excalidraw")));

        await File.WriteAllTextAsync(Path.Combine(_workspace, "mine.markdraw"), MarkdrawApp.DefaultPipelineScene, Ct);
        await markdraw.Request("open", new MarkdrawOpen("/work/mine.markdraw"));
        Assert.Equal(MarkdrawApp.DefaultPipelineScene, markdraw.App.State.Content);
    }

    [Fact]
    public async Task DataStudioQueriesAWorkspaceCsvAndExportsItsTableAndDiagramThere()
    {
        Directory.CreateDirectory(Path.Combine(_workspace, "sales"));
        await File.WriteAllTextAsync(Path.Combine(_workspace, "sales", "deals.csv"), "Deal,Stage,Amount\nAlpha,Won,100\nBeta,Won,50\nGamma,Lost,10\n", Ct);
        await using var os = Host("local");
        var data = await os.Install<DataStudioApp>();

        await data.Request("query", new DataStudioQuery("SELECT Stage, SUM(Amount) FROM /work/sales/deals.csv GROUP BY Stage"));
        Assert.Contains(data.App.State.Rows, row => row.Contains("Won") && row.Contains("150"));

        await data.Request("export-csv", new DataStudioExportCsv("/work/sales/by-stage.csv"));
        Assert.Contains("Won", await File.ReadAllTextAsync(Path.Combine(_workspace, "sales", "by-stage.csv"), Ct), StringComparison.Ordinal);
        Assert.Equal("/work/sales/by-stage.csv", data.App.State.LastExportPath);

        await data.Request("to-markdraw", new DataStudioToMarkdraw("/work/sales/lineage.markdraw"));
        Assert.Contains("```markdraw", await File.ReadAllTextAsync(Path.Combine(_workspace, "sales", "lineage.markdraw"), Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task InosQueryDbReadsAWorkspaceCsv()
    {
        await File.WriteAllTextAsync(Path.Combine(_workspace, "pipeline.csv"), "Owner,ARR\nMarte,100\nHenrik,40\nMarte,20\n", Ct);
        await using var os = Host("local");
        using var owner = os.Edge.Enter(os.Edge.Person("local", "local", new BrainId("local")));
        var data = os.Get<IData>(new NeuronId(new BrainId("local"), "ino.data", "default"));

        var result = await data.Query("SELECT Owner, SUM(ARR) FROM /work/pipeline.csv GROUP BY Owner");

        Assert.True(result.Ok, result.Text);
        Assert.Contains("pipeline.csv", System.Text.Json.JsonSerializer.Serialize(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnArtCraftStudioOpensTheWorkspaceFileItWorksOn()
    {
        await File.WriteAllBytesAsync(Path.Combine(_workspace, "holiday.png"), [137, 80, 78, 71], Ct);
        await using var os = Host("local");
        var studio = await os.Install<PhotoCraftStudioScreen>();

        await studio.Request("open", new CreativeStudioOpen(StudioId: "photocraft"));

        Assert.Equal("/work/holiday.png", studio.App.State.ActiveDocument);
    }

    [Fact]
    public async Task ResolvesCanonicalVfsMountsWorkLocalAndDriveAndAutoCreatesParentFolders()
    {
        var localDiskBase = PathConfinement.Normalize(Directory.CreateTempSubdirectory("local-disk-").FullName);
        var localDiskRoot = Path.Combine(localDiskBase, "Documents");
        var driveRoot = PathConfinement.Normalize(Directory.CreateTempSubdirectory("google-drive-").FullName);
        try
        {
            Directory.CreateDirectory(Path.Combine(localDiskRoot, "sub"));
            await File.WriteAllTextAsync(Path.Combine(localDiskRoot, "sub", "hero.svg"), "<svg/>", Ct);
            Directory.CreateDirectory(Path.Combine(driveRoot, "shared"));
            await File.WriteAllTextAsync(Path.Combine(driveRoot, "shared", "deck.fig"), "fig-data", Ct);

            await using var os = Host("alice");
            var brain = new BrainId("alice");
            os.With<IStorage>(
                BrainWorkspaceFiles.ConnectionKey(brain, BrainWorkspaceFiles.LocalMount),
                new ConfinedDiskStorage([new LocalRoot("Documents", localDiskRoot)], new InMemoryOperations(), coordinator: new ConfinedDiskCoordinator(), shape: ConfinedDiskShape.ThisComputer));
            os.With<IStorage>(
                BrainWorkspaceFiles.ConnectionKey(brain, BrainWorkspaceFiles.DriveMount),
                new ConfinedDiskStorage([new LocalRoot("drive-root", driveRoot)], new InMemoryOperations(), coordinator: new ConfinedDiskCoordinator(), shape: ConfinedDiskShape.ThisComputer));

            using var person = os.Edge.Enter(os.Edge.Person("alice", "alice", brain));
            var vfs = new BrainWorkspaceFiles(os.Services.GetRequiredService<IntoChat.OS.Capabilities.ICapabilityBroker>(), brain);

            // Auto-creates nested parent folders under /work
            var written = await vfs.Write("/work/nested/deep/a.fig", "hello-fig"u8.ToArray(), ct: Ct);
            Assert.Equal("a.fig", written.Name);
            Assert.Equal("/work/nested/deep/a.fig", await vfs.Located("/work/nested/deep/a.fig", Ct));
            Assert.Equal("hello-fig", Encoding.UTF8.GetString((await vfs.Read("/work/nested/deep/a.fig", ct: Ct))!));

            // Resolves /local/ and /drive/ mounts
            Assert.Equal("/local/Documents/sub/hero.svg", await vfs.Located("/local/Documents/sub/hero.svg", Ct));
            Assert.Equal("<svg/>", Encoding.UTF8.GetString((await vfs.Read("/local/Documents/sub/hero.svg", ct: Ct))!));
            Assert.Equal("/drive/shared/deck.fig", await vfs.Located("/drive/shared/deck.fig", Ct));
            Assert.Equal("fig-data", Encoding.UTF8.GetString((await vfs.Read("/drive/shared/deck.fig", ct: Ct))!));

            // FilesQueryService emits canonical DisplayPath preserving subfolders and mount prefix
            var query = new FilesQueryService(os.Services.GetRequiredService<IntoChat.OS.Capabilities.ICapabilityBroker>());
            var workRoot = await query.BrowseAsync(brain, BrainWorkspaceFiles.ConnectionKey(brain, BrainWorkspaceFiles.WorkMount), ct: Ct);
            var workFolder = Assert.Single(workRoot.Items);
            Assert.Equal("/work", workFolder.DisplayPath);

            var nestedPage = await query.BrowseAsync(brain, BrainWorkspaceFiles.ConnectionKey(brain, BrainWorkspaceFiles.WorkMount), workFolder.ItemId, ct: Ct);
            var nestedDir = Assert.Single(nestedPage.Items, i => i.Name == "nested");
            Assert.Equal("/work/nested", nestedDir.DisplayPath);

            var deepPage = await query.BrowseAsync(brain, BrainWorkspaceFiles.ConnectionKey(brain, BrainWorkspaceFiles.WorkMount), nestedDir.ItemId, ct: Ct);
            var deepDir = Assert.Single(deepPage.Items, i => i.Name == "deep");
            var filePage = await query.BrowseAsync(brain, BrainWorkspaceFiles.ConnectionKey(brain, BrainWorkspaceFiles.WorkMount), deepDir.ItemId, ct: Ct);
            var figEntry = Assert.Single(filePage.Items, i => i.Name == "a.fig");
            Assert.Equal("/work/nested/deep/a.fig", figEntry.DisplayPath);

            var localRoots = await query.BrowseAsync(brain, BrainWorkspaceFiles.ConnectionKey(brain, BrainWorkspaceFiles.LocalMount), ct: Ct);
            var docsRoot = Assert.Single(localRoots.Items);
            var localSubPage = await query.BrowseAsync(brain, BrainWorkspaceFiles.ConnectionKey(brain, BrainWorkspaceFiles.LocalMount), docsRoot.ItemId, ct: Ct);
            var subDir = Assert.Single(localSubPage.Items, i => i.Name == "sub");
            var heroPage = await query.BrowseAsync(brain, BrainWorkspaceFiles.ConnectionKey(brain, BrainWorkspaceFiles.LocalMount), subDir.ItemId, ct: Ct);
            var heroEntry = Assert.Single(heroPage.Items, i => i.Name == "hero.svg");
            Assert.Equal("/local/Documents/sub/hero.svg", heroEntry.DisplayPath);
        }
        finally
        {
            try { Directory.Delete(localDiskBase, recursive: true); } catch (IOException) { }
            try { Directory.Delete(driveRoot, recursive: true); } catch (IOException) { }
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_workspace, recursive: true); }
        catch (IOException) { }
    }

    private TestOS Host(string brain)
    {
        var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(PhotoCraftStudioScreen).Assembly);
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.With<IStorage>(BrainWorkspaceFiles.ConnectionKey(new BrainId(brain)), new ConfinedDiskStorage([new LocalRoot(LocalCloudNeuron.RootId, _workspace)], new InMemoryOperations(), coordinator: new ConfinedDiskCoordinator(),
            shape: ConfinedDiskShape.Workspace(null, WorkspaceNames.IsHiddenOrSecretSegment)));
        return os;
    }
}
