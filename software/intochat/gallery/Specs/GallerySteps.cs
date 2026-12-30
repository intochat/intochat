using System.Text.Json;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Gallery.Contracts;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Gallery.Specs;

[Binding]
public sealed class GallerySteps : IAsyncDisposable
{
    private SoftwareTestHarness<GallerySoftware>? _harness;
    private GalleryMediaItem[] _filtered = [];
    private string _lastScreenJson = string.Empty;
    private TestMeterCollector? _meterCollector;

    private IMediaGallery Gallery => _harness!.Get<IMediaGallery>(IMediaGallery.DefaultKey);

    [Given(@"""(.*)"" and ""(.*)"" exist")]
    public async Task GivenMediaFilesExist(string firstUri, string secondUri)
    {
        var mounts = new FakeStorageMounts(
        [
            new StorageMount("alice/local/default", "local", new StaticStorageMount("local", [firstUri])),
            new StorageMount("alice/gdrive/default", "gdrive", new StaticStorageMount("gdrive", [secondUri])),
        ]);

        _harness = await SoftwareTestHarness<GallerySoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "alice",
            configureFakes: services => services.AddSingleton<IStorageMounts>(mounts));
    }

    [When(@"MediaGallery scans mounts and filters by ""(.*)""")]
    public async Task WhenScansAndFilters(string category)
    {
        await Gallery.ScanMountsAsync();
        _filtered = await Gallery.ListAsync(category);
    }

    [Then(@"""(.*)"" is listed with 1-click studio launch intent for ""(.*)""")]
    public void ThenListedWithStudioIntent(string fileName, string expectedStudio)
    {
        var item = Assert.Single(_filtered, i => string.Equals(i.FileName, fileName, StringComparison.Ordinal));
        Assert.Equal(expectedStudio, item.StudioLaunchIntent);
    }

    [When(@"""storage\.item\.changed"" fires for a new ""(.*)""")]
    public Task WhenStorageItemChangedFires(string storageUri)
        => Gallery.OnStorageItemChangedAsync(new StorageItemChanged(
            new StorageUri(storageUri),
            ItemKind.File,
            StorageChangeKind.Created,
            DateTimeOffset.UnixEpoch));

    [Then(@"Gallery reactively includes ""(.*)"" under ""(.*)""")]
    public async Task ThenGalleryIncludesUnderCategory(string fileName, string category)
    {
        var items = await Gallery.ListAsync(category);
        Assert.Contains(items, i => string.Equals(i.FileName, fileName, StringComparison.Ordinal));
    }

    [When(@"the owner opens ""(.*)"", searches ""(.*)"", and opens the lightbox")]
    public async Task WhenOwnerOpensGallerySearchesAndOpensLightbox(string screenAlias, string query)
    {
        Assert.Equal("app.gallery", screenAlias);
        _meterCollector?.Dispose();
        _meterCollector = new TestMeterCollector("intochat.gallery.smart_searches");

        var screen = _harness!.Get<IGalleryScreen>("default");
        await screen.Open();
        await screen.Dispatch(new Command(".", "gallery.ui.search", JsonDocument.Parse($"{{\"value\":\"{query}\"}}").RootElement));
        await screen.Dispatch(new Command(".", "gallery.ui.open-lightbox", JsonDocument.Parse("{\"assetId\":\"asset-hero-psd\"}").RootElement));
        var view = await screen.Read();
        Assert.NotNull(view);
        _lastScreenJson = view!.View.GetRawText();
    }

    [Then(@"""(.*)"" displays OCR metadata and records smart search telemetry")]
    public void ThenLightboxDisplaysOcrAndTelemetry(string modalKey)
    {
        Assert.Contains(modalKey, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("OCR: IntoChat OS v1.6 Launch Keyframe", _lastScreenJson, StringComparison.Ordinal);
        Assert.True(_meterCollector!.GetLongSum("intochat.gallery.smart_searches") >= 1, "Expected intochat.gallery.smart_searches >= 1.");
    }

    public async ValueTask DisposeAsync()
    {
        _meterCollector?.Dispose();
        _meterCollector = null;

        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeStorageMounts(IReadOnlyList<StorageMount> mounts) : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult(mounts);
    }

    private sealed class StaticStorageMount(string name, string[] uris) : IStorage
    {
        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor(name, "local", new Quota(default, 0, null, false), ItemFlags.None));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([new Item(new ItemId(name), name, ItemKind.Folder, 0, DateTimeOffset.UnixEpoch, ItemFlags.None)]);

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
        {
            var items = uris
                .Select(uri =>
                {
                    var fileName = uri[(uri.LastIndexOf('/') + 1)..];
                    return new Item(new ItemId(uri), fileName, ItemKind.File, 128, DateTimeOffset.UnixEpoch, ItemFlags.None);
                })
                .ToArray();
            return Task.FromResult(new Page<Item>(items, null));
        }

        public Task<Item> Stat(ItemId id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => Task.FromResult(new Page<Item>([], null));
        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Item>>([]);
        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
