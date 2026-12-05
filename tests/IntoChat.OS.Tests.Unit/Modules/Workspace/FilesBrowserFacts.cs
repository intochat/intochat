using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Conformance.Storage;
using DigitalBrain.UI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

public sealed class FilesBrowserFacts
{
    private const string Brain = "owner";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Domain_value_objects_enforce_single_segment_names_and_inline_size_limit()
    {
        Assert.Equal("report-2026.md", ValidFileName.Parse("  report-2026.md  ").Value);
        Assert.Throws<ArgumentException>(() => ValidFileName.Parse(""));
        Assert.Throws<ArgumentException>(() => ValidFileName.Parse("   "));
        Assert.Throws<ArgumentException>(() => ValidFileName.Parse("../secret.txt"));
        Assert.Throws<ArgumentException>(() => ValidFileName.Parse("nested/file.txt"));

        Assert.Equal("hello", InlineTextContent.Parse("hello").Text);
        Assert.Throws<InvalidOperationException>(() => InlineTextContent.Parse(new string('a', InlineTextContent.MaxBytes + 1)));

        Assert.Equal("Windows Storage", FilesContentClassification.FormatStorageLabel("5584b766030a4193913bc55bf278b487", "windows"));
        Assert.Equal("Local Disk", FilesContentClassification.FormatStorageLabel(Guid.NewGuid().ToString(), "local"));
        Assert.Equal("Documents", FilesContentClassification.FormatStorageLabel("Documents", "local"));
    }

    [Fact]
    public async Task Files_catalog_bundle_and_dock_tile_are_discovered_without_legacy_sdui_screen()
    {
        var compiled = Assert.Single(CompiledApps.Of(typeof(AppsModule).Assembly), app => app.Bundle.Name == "files");
        Assert.Equal(typeof(FilesBrowserNeuron), compiled.AppType);
        Assert.Equal(typeof(FilesBrowserNeuron).AssemblyQualifiedName, compiled.Bundle.CompiledType);
        Assert.Equal(("Files", "folder", 2, "Workspace", false), (
            compiled.Bundle.Manifest.Title,
            compiled.Bundle.Manifest.Icon,
            compiled.Bundle.Manifest.Dock,
            compiled.Bundle.Manifest.Category,
            compiled.Bundle.Manifest.Headless));
        Assert.Contains("storage@1", compiled.Bundle.Manifest.Requires!.Capabilities ?? []);

        // FilesBrowserNeuron is headless (not an IScreen) and carries [OwnerSurface].
        Assert.False(typeof(IScreen).IsAssignableFrom(typeof(FilesBrowserNeuron)));
        Assert.True(Attribute.IsDefined(typeof(FilesBrowserNeuron), typeof(OwnerSurfaceAttribute)));
        Assert.Equal("files.browser", typeof(FilesBrowserNeuron).GetCustomAttributes(typeof(NeuronAttribute), false).Cast<NeuronAttribute>().Single().Type);

        // Legacy app.files SDUI screen is gone.
        Assert.DoesNotContain(
            typeof(AppsModule).Assembly.GetTypes(),
            type => type.GetCustomAttributes(typeof(NeuronAttribute), false).Cast<NeuronAttribute>().Any(n => n.Type == "app.files"));

        // InstalledAppsNeuron surfaces the Files tile for LiveDesktopShell dock.
        var catalog = new FeatureCatalog([typeof(AppsModule).Assembly]);
        var sp = new ServiceCollection().AddSingleton(catalog).BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = sp);
        os.Register<InstalledAppsNeuron>();
        using var caller = os.Edge.Enter(os.Edge.Person("owner", "owner", new BrainId(Brain)));

        var tiles = await os.Get<IInstalledApps>(new NeuronId(new BrainId(Brain), "apps.installed", "default")).List();
        var filesTile = Assert.Single(tiles, t => t.Id == "files");
        Assert.Equal(("Files", "folder", "Workspace", 2), (filesTile.Title, filesTile.Icon, filesTile.Category, filesTile.Dock));
    }

    [Fact]
    public async Task Queries_list_storages_browse_search_and_preview_without_mutating_state()
    {
        var disk = new InMemoryStorage("Workspace Disk", kind: "local", quota: new Quota(QuotaState.Known, Used: 500, Total: 2000));
        var docs = disk.AddFolder(disk.Root, "docs");
        var mdFile = disk.AddFile(docs, "architecture.md", "# Warm Ink\nHeadless DDD\n"u8.ToArray());
        var imgFile = disk.AddFile(docs, "diagram.png", [0x89, 0x50, 0x4E, 0x47]);
        var binFile = disk.AddFile(docs, "archive.bin", [0x00, 0x01, 0x02]);

        var failing = new FailingStorage();
        await using var os = CreateOs(("disk", disk), ("broken", failing));
        using var person = AsPerson(os);
        var browser = Browser(os);

        // 1. ListStorages
        var storages = await browser.ListStorages(Ct);
        Assert.Equal(2, storages.Length);
        var healthy = Assert.Single(storages, s => s.Connection == "disk");
        Assert.Equal(("local", 500L, 2000L), (healthy.Kind, healthy.UsedBytes, healthy.TotalBytes));
        Assert.Null(healthy.Error);
        var brokenSummary = Assert.Single(storages, s => s.Connection == "broken");
        Assert.Equal("unavailable", brokenSummary.Error);

        // 2. Browse roots & folder
        var roots = await browser.Browse("disk", ct: Ct);
        Assert.Null(roots.Error);
        Assert.Null(roots.FolderId);
        Assert.Empty(roots.Breadcrumbs);
        Assert.Single(roots.Items);

        var docsPage = await browser.Browse("disk", docs.Value, ct: Ct);
        Assert.Null(docsPage.Error);
        Assert.Equal(docs.Value, docsPage.FolderId);
        Assert.Equal(2, docsPage.Breadcrumbs.Length);
        Assert.Equal("docs", docsPage.Breadcrumbs[^1].Name);
        Assert.NotNull(docsPage.UploadTicketBaseUrl);
        Assert.Contains("/upload-ticket", docsPage.UploadTicketBaseUrl, StringComparison.Ordinal);

        var mdEntry = Assert.Single(docsPage.Items, i => i.Name == "architecture.md");
        Assert.Equal("file", mdEntry.Kind);
        Assert.NotNull(mdEntry.ContentUrl);
        Assert.Equal($"neuron://{Brain}/disk.files/docs/architecture.md", mdEntry.NeuronUri);

        // 3. Search across all storages (handles broken storage gracefully)
        var search = await browser.Search("architecture", everywhere: true, ct: Ct);
        Assert.Equal("architecture", search.Query);
        var okGroup = Assert.Single(search.Groups, g => g.Connection == "disk");
        Assert.False(okGroup.Failed);
        Assert.Contains(okGroup.Items, i => i.Name == "architecture.md");
        var failedGroup = Assert.Single(search.Groups, g => g.Connection == "broken");
        Assert.True(failedGroup.Failed);

        // 4. Preview markdown, image, binary, folder
        var mdPreview = await browser.Preview("disk", mdFile.Value, Ct);
        Assert.Equal("markdown", mdPreview.Kind);
        Assert.Contains("Headless DDD", mdPreview.TextContent, StringComparison.Ordinal);
        Assert.True(mdPreview.Editable);
        Assert.Null(mdPreview.Note);

        var imgPreview = await browser.Preview("disk", imgFile.Value, Ct);
        Assert.Equal("image", imgPreview.Kind);
        Assert.NotNull(imgPreview.ContentUrl);
        Assert.Null(imgPreview.TextContent);

        var binPreview = await browser.Preview("disk", binFile.Value, Ct);
        Assert.Equal("binary", binPreview.Kind);
        Assert.Null(binPreview.TextContent);
        Assert.False(binPreview.Editable);
        Assert.NotNull(binPreview.Note);

        var folderPreview = await browser.Preview("disk", docs.Value, Ct);
        Assert.Equal("folder", folderPreview.Kind);
        Assert.False(folderPreview.Editable);

        // Queries never populate grain operations state.
        Assert.Empty(await browser.ListOperations(Ct));
    }

    [Fact]
    public async Task Commands_validate_invariants_execute_via_operations_and_emit_files_changed()
    {
        var disk = new InMemoryStorage("Workspace Disk", kind: "local");
        var docs = disk.AddFolder(disk.Root, "docs");
        var archive = disk.AddFolder(disk.Root, "archive");

        await using var os = CreateOs(("disk", disk));
        os.Confirmations.Policy = ConfirmationPolicy.Never;

        var published = new ConcurrentQueue<FilesChanged>();
        await os.ClusterListeners.Listen<FilesChanged>("files-test", (_, signal, _) =>
        {
            published.Enqueue(signal);
            return Task.CompletedTask;
        });

        using var person = AsPerson(os);
        var browser = Browser(os);

        // CreateFolder
        var mkdirStatus = await browser.CreateFolder("disk", docs.Value, "reports", Ct);
        await os.Idle();
        Assert.Contains(published, c => c.Connection == "disk" && c.FolderId == docs.Value && c.Action == "create-folder");

        // WriteTextFile
        var writeStatus = await browser.WriteTextFile("disk", docs.Value, "plan.txt", "step 1", ConflictPolicy.Fail, Ct);
        await os.Idle();
        Assert.False(string.IsNullOrWhiteSpace(writeStatus.Id));

        var docsListing = await browser.Browse("disk", docs.Value, ct: Ct);
        var planEntry = Assert.Single(docsListing.Items, i => i.Name == "plan.txt");

        // Rename
        var renameStatus = await browser.Rename("disk", planEntry.ItemId, "roadmap.txt", Ct);
        await os.Idle();
        Assert.False(string.IsNullOrWhiteSpace(renameStatus.Id));

        // Transfer (Copy)
        var copyStatus = await browser.Transfer("disk", planEntry.ItemId, "disk", archive.Value, isMove: false, ConflictPolicy.Fail, Ct);
        await os.Idle();
        Assert.False(string.IsNullOrWhiteSpace(copyStatus.Id));
        var archiveListing = await browser.Browse("disk", archive.Value, ct: Ct);
        Assert.Contains(archiveListing.Items, i => i.Name == "roadmap.txt");

        // Trash
        var trashStatus = await browser.Trash("disk", planEntry.ItemId, Ct);
        await os.Idle();

        // CancelOperation (safe on completed or in-flight operation)
        await browser.CancelOperation(mkdirStatus.Id, Ct);

        // Verify tracked operations state
        var ops = await browser.ListOperations(Ct);
        Assert.Contains(ops, o => o.Id == mkdirStatus.Id && o.Done && !o.Failed && o.Status == "Completed");
        Assert.Contains(ops, o => o.Id == trashStatus.Id && o.Done && !o.Failed && o.Status == "Moved to trash");

        // Verify FilesChanged was emitted for every successful write
        var actions = published.Select(c => c.Action).ToArray();
        Assert.Contains("create-folder", actions);
        Assert.Contains("write-text", actions);
        Assert.Contains("rename", actions);
        Assert.Contains("copy", actions);
        Assert.Contains("trash", actions);
    }

    [Fact]
    public async Task Typed_command_signals_route_to_files_browser_handlers()
    {
        var disk = new InMemoryStorage("Workspace Disk", kind: "local");
        var docs = disk.AddFolder(disk.Root, "docs");

        await using var os = CreateOs(("disk", disk));
        os.Confirmations.Policy = ConfirmationPolicy.Never;
        using var person = AsPerson(os);
        var browser = Browser(os);
        await os.Activate(FilesBrowserDefaults.Id(new BrainId(Brain)));

        await os.ForBrain(Brain).Publish(new FilesCreateFolderCommand("disk", docs.Value, "via-signal"), Ct);
        await os.ForBrain(Brain).Publish(new FilesWriteTextCommand("disk", docs.Value, "hello.txt", "world"), Ct);
        await os.Idle();

        var ops = await browser.ListOperations(Ct);
        Assert.Equal(2, ops.Length);
        Assert.Contains(ops, o => o.Label == "Create folder via-signal" && o.Done && !o.Failed);
        Assert.Contains(ops, o => o.Label == "Write hello.txt" && o.Done && !o.Failed);
    }

    [Fact]
    public void Wire_dtos_serialize_with_exact_camel_case_schema()
    {
        var dto = new DirectoryPageDto(
            Connection: "disk",
            FolderId: "f1",
            Breadcrumbs: [new BreadcrumbDto("disk", "f1", "Documents")],
            Items: [new DirectoryEntryDto("disk", "i1", "readme.md", "file", 42, DateTimeOffset.UnixEpoch, ["read", "write"], "/brains/owner/storage/disk/items/i1", "neuron://owner/disk.files/readme.md")],
            NextCursor: null,
            UploadTicketBaseUrl: "/brains/owner/storage/disk/items/f1/upload-ticket",
            Error: null);

        var json = JsonSerializer.Serialize(dto, FilesBrowserJsonContext.Default.DirectoryPageDto);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("disk", root.GetProperty("connection").GetString());
        Assert.Equal("f1", root.GetProperty("folderId").GetString());
        Assert.Equal("/brains/owner/storage/disk/items/f1/upload-ticket", root.GetProperty("uploadTicketBaseUrl").GetString());
        var item = root.GetProperty("items")[0];
        Assert.Equal("readme.md", item.GetProperty("name").GetString());
        Assert.Equal("neuron://owner/disk.files/readme.md", item.GetProperty("neuronUri").GetString());
        Assert.Equal("read", item.GetProperty("flags")[0].GetString());
    }

    [Fact]
    public async Task Cross_brain_caller_is_refused()
    {
        var disk = new InMemoryStorage("Workspace Disk", kind: "local");

        await using var os = CreateOs(("disk", disk));
        using var foreign = os.Edge.Enter(os.Edge.Person("eve", "eve", new BrainId("other")));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Browser(os).ListStorages(Ct));
    }

    private static TestOS CreateOs(params (string Key, IStorage Storage)[] storages)
    {
        var os = TestOS.Local();
        foreach (var (key, storage) in storages)
        {
            os.With<IStorage>(key, storage);
        }

        os.Register<FilesBrowserNeuron>();
        return os;
    }

    private static IDisposable AsPerson(TestOS os) => os.Edge.Enter(os.Edge.Person("owner", "owner", new BrainId(Brain)));

    private static IFilesBrowser Browser(TestOS os) => os.Get<IFilesBrowser>(FilesBrowserDefaults.Id(new BrainId(Brain)));

    private sealed class FailingStorage : IStorage
    {
        public Task<StorageDescriptor> Describe(CancellationToken ct = default) => throw new Unavailable(null);
        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default) => throw new Unavailable(null);
        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default) => throw new Unavailable(folder);
        public Task<Item> Stat(ItemId id, CancellationToken ct = default) => throw new Unavailable(id);
        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) => throw new Unavailable(id);
        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default) => throw new Unavailable(null);
        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => throw new Unavailable(null);
        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => throw new Unavailable(id);
        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => throw new Unavailable(item);
        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default) => throw new Unavailable(null);
    }
}
