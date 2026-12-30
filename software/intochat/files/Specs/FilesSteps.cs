using IntoChat.Software.Files.Contracts;
using IntoChat.Software.Files.Internal;
using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.UI;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Files.Specs;

[Binding]
public sealed class FilesSteps : IAsyncDisposable
{
    private SoftwareTestHarness<FilesSoftware>? _harness;
    private string? _tempRoot;
    private InMemoryStorageMount? _cloudMount;
    private InMemoryStorageMount? _gdriveMount;
    private StorageMountSummary[]? _mounts;
    private readonly List<ConfinementDenied> _capturedExceptions = [];
    private StorageRef? _copiedRef;
    private byte[]? _sourceBytes;
    private InMemoryStorageMount? _localScreenMount;
    private InMemoryStorageMount? _gdriveScreenMount;
    private InMemoryPersistentState<FilesScreenState>? _screenState;
    private FilesScreen? _screen;
    private string? _lastScreenJson;
    private MeterListener? _meterListener;
    private long _ioBytes;
    private long _searches;
    private long _opens;

    private IFilesExplorer Explorer => _harness!.Get<IFilesExplorer>();
    private ILocalDiskStorage LocalDisk => _harness!.Get<ILocalDiskStorage>();

    [Given(@"""(.*)"" has consented root ""(.*)"" and mounted ""(.*)""")]
    public async Task GivenHasConsentedRootAndMounted(string user, string rootFolderName, string _)
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-files-spec-{Guid.NewGuid():N}");
        var projectsDir = Path.Combine(_tempRoot, rootFolderName);
        Directory.CreateDirectory(projectsDir);

        _cloudMount = new InMemoryStorageMount("IntoChat Cloud", "intochat.cloud");
        _gdriveMount = new InMemoryStorageMount("Google Drive", "google.drive");

        _harness = await SoftwareTestHarness<FilesSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton<IStorageMounts>(sp =>
                    new CompositeStorageMounts(
                        user,
                        () => _harness!.Get<ILocalDiskStorage>(),
                        _cloudMount,
                        _gdriveMount));
            });

        await LocalDisk.ConfigureRootsAsync([_tempRoot]);
    }

    [When(@"""(.*)"" lists mounts in IFilesExplorer")]
    public async Task WhenListsMounts(string _)
    {
        _mounts = await Explorer.ListMountsAsync();
    }

    [Then(@"mounts include ""(.*)"", ""(.*)"", and ""(.*)""")]
    public void ThenMountsInclude(string first, string second, string third)
    {
        Assert.NotNull(_mounts);
        var uris = _mounts!.Select(static m => m.RootUri.Value).ToArray();
        Assert.Contains(first, uris);
        Assert.Contains(second, uris);
        Assert.Contains(third, uris);
    }

    [When(@"""(.*)"" attempts to read ""(.*)"" or ""(.*)""")]
    public async Task WhenAttemptsToReadSensitivePaths(string _, string firstUri, string secondUri)
    {
        _capturedExceptions.Clear();
        foreach (var uri in new[] { firstUri, secondUri })
        {
            try
            {
                await LocalDisk.Read(new ItemId(uri), null);
            }
            catch (ConfinementDenied ex)
            {
                _capturedExceptions.Add(ex);
            }
        }
    }

    [Then(@"LocalDiskStorage rejects the call with ConfinementDenied")]
    public void ThenLocalDiskRejectsWithConfinementDenied()
    {
        Assert.Equal(2, _capturedExceptions.Count);
        Assert.All(_capturedExceptions, static ex => Assert.IsType<ConfinementDenied>(ex));
    }

    [Given(@"^""([^""]*)"" contains ""([^""]*)""$")]
    public void GivenFileContains(string uri, string content)
    {
        const string prefix = "storage://gdrive/";
        var relative = uri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? uri[prefix.Length..] : uri;
        _sourceBytes = Encoding.UTF8.GetBytes(content);
        _gdriveMount!.Put(relative, _sourceBytes);
    }

    [When(@"""(.*)"" copies ""(.*)"" to ""(.*)""")]
    public async Task WhenCopiesAcrossMounts(string _, string sourceUri, string targetFolderUri)
    {
        _copiedRef = await Explorer.CopyAcrossMountsAsync(new StorageUri(sourceUri), new StorageUri(targetFolderUri));
    }

    [Then(@"""(.*)"" exists with identical SHA-256 and emits ""(.*)""")]
    public async Task ThenCopiedFileExistsWithMatchingShaAndSignal(string expectedUri, string expectedSignal)
    {
        Assert.NotNull(_copiedRef);
        Assert.Equal(expectedUri, _copiedRef!.Uri.Value);

        var localContent = await LocalDisk.Read(new ItemId(expectedUri), null);
        var expectedHash = SHA256.HashData(_sourceBytes!);
        var actualHash = SHA256.HashData(localContent.Bytes.Span);
        Assert.Equal(expectedHash, actualHash);

        IReadOnlyList<StorageItemChanged> emitted = [];
        for (var i = 0; i < 50; i++)
        {
            emitted = _harness!.EmittedSignals<StorageItemChanged>();
            if (emitted.Any(s => string.Equals(s.Uri.Value, expectedUri, StringComparison.Ordinal)))
            {
                break;
            }

            await Task.Delay(20);
        }

        Assert.NotEmpty(emitted);
        Assert.Equal("storage.item.changed", expectedSignal);
        Assert.Contains(emitted, s => string.Equals(s.Uri.Value, expectedUri, StringComparison.Ordinal));
    }

    [Given(@"""(.*)"" contains ""(.*)"" and Google Drive mount contains ""(.*)""")]
    public void GivenDownloadsAndGoogleDriveContain(string localFolder, string localFile, string gdriveFile)
    {
        _meterListener?.Dispose();
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "intochat.storage.io_bytes") { Interlocked.Add(ref _ioBytes, measurement); }
            else if (instrument.Name == "intochat.files.searches") { Interlocked.Add(ref _searches, measurement); }
            else if (instrument.Name == "intochat.files.opens") { Interlocked.Add(ref _opens, measurement); }
        });
        _meterListener.Start();

        _localScreenMount = new InMemoryStorageMount("Local Disk", "local-disk", rootFolderName: localFolder);
        _localScreenMount.Put($"{localFolder}/{localFile}", Encoding.UTF8.GetBytes("PK\x03\x04-xlsx-demo-workbook"));
        _gdriveScreenMount = new InMemoryStorageMount("Google Drive", "google.drive");
        _gdriveScreenMount.Put(gdriveFile, Encoding.UTF8.GetBytes("%PDF-1.7 Q4 Targets"));
    }

    [When(@"the owner opens ""(.*)""")]
    public async Task WhenOwnerOpensFilesScreen(string screenAlias)
    {
        Assert.Equal("app.files", screenAlias);
        var mounts = new TwoSourceStorageMounts(_localScreenMount!, _gdriveScreenMount!);
        _screenState = new InMemoryPersistentState<FilesScreenState>();
        _screen = new FilesScreen(_screenState, mounts);
        await _screen.On(new FilesOpen());
        _lastScreenJson = ViewValidation.Serialize(_screen.Render()).Replace("\\u00B7", "·", StringComparison.OrdinalIgnoreCase);
    }

    [Then(@"""(.*)"" shows icon ""(.*)"", source badge ""(.*)"", and action ""(.*)""")]
    public void ThenFileShowsIconSourceAndAction(string fileName, string iconFile, string sourceBadge, string actionLabel)
    {
        Assert.NotNull(_lastScreenJson);
        Assert.Contains(fileName, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(iconFile, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(sourceBadge, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(actionLabel, _lastScreenJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"emptyState\"", _lastScreenJson, StringComparison.Ordinal);
    }

    [Then(@"""(.*)"" shows icon ""(.*)"" and source badge ""(.*)""")]
    public void ThenFileShowsIconAndSource(string fileName, string iconFile, string sourceBadge)
    {
        Assert.NotNull(_lastScreenJson);
        Assert.Contains(fileName, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(iconFile, _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(sourceBadge, _lastScreenJson, StringComparison.Ordinal);
    }

    [When(@"the owner filters ""(.*)"" by ""(.*)"", selects ""(.*)"", and switches to ""(.*)"" view")]
    public async Task WhenOwnerFiltersSelectsAndSwitchesView(string _, string typeFilter, string fileName, string viewMode)
    {
        await _screen!.On(new FilesSearch("Book1"));
        await _screen.On(new FilesSearch(""));
        await _screen.On(new FilesToggleFilter(typeFilter));
        var target = Assert.Single(_screen.Entries, e => string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase));
        Assert.Null(_screenState!.State.Entries);
        await _screen.On(new FilesSelectFile(target.Id));
        await _screen.On(new FilesOpenInApp(target.Id));
        await _screen.On(new FilesToggleViewMode(viewMode));
        _lastScreenJson = ViewValidation.Serialize(_screen.Render()).Replace("\\u00B7", "·", StringComparison.OrdinalIgnoreCase);
    }

    [Then(@"only ""(.*)"" is shown in Thumbnail Grid mode and the inspector displays its SHA-256 and Custody lease")]
    public void ThenOnlyFileShownInGridWithInspectorMetadata(string fileName)
    {
        Assert.NotNull(_lastScreenJson);
        Assert.Contains("\"kind\":\"grid\"", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains($"grid-card:", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains(fileName, _lastScreenJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Q4_Targets.pdf", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("SHA-256", _lastScreenJson, StringComparison.Ordinal);
        Assert.Contains("OwnerTrusted", _lastScreenJson, StringComparison.Ordinal);
        Assert.True(Interlocked.Read(ref _ioBytes) > 0);
        Assert.True(Interlocked.Read(ref _searches) >= 1);
        Assert.True(Interlocked.Read(ref _opens) >= 1);
    }

    public async ValueTask DisposeAsync()
    {
        _meterListener?.Dispose();
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }

        if (_tempRoot is not null && Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); }
            catch (IOException) { }
        }
    }

    private sealed class CompositeStorageMounts(
        string brain,
        Func<IStorage> localFactory,
        IStorage cloud,
        IStorage gdrive) : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brainId, CancellationToken ct = default)
        {
            var id = string.IsNullOrEmpty(brainId.Value) ? brain : brainId.Value;
            IReadOnlyList<StorageMount> list =
            [
                new StorageMount($"{id}/local/default", "local", localFactory()),
                new StorageMount($"{id}/local-cloud/default", "cloud", cloud),
                new StorageMount($"{id}/gdrive/default", "gdrive", gdrive),
            ];
            return Task.FromResult(list);
        }
    }

    private sealed class TwoSourceStorageMounts(IStorage local, IStorage gdrive) : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brainId, CancellationToken ct = default)
        {
            var id = string.IsNullOrEmpty(brainId.Value) ? "alice" : brainId.Value;
            IReadOnlyList<StorageMount> list =
            [
                new StorageMount($"{id}/local/default", "local", local, StorageSourceKind.LocalPc),
                new StorageMount($"{id}/gdrive/default", "gdrive", gdrive, StorageSourceKind.GoogleDrive),
            ];
            return Task.FromResult(list);
        }
    }

    private sealed class InMemoryStorageMount(string label, string kind, string? rootFolderName = null) : IStorage
    {
        private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public void Put(string relativePath, byte[] bytes) => _files[relativePath.TrimStart('/')] = bytes;

        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor(label, kind, Quota.Unknown, ItemFlags.Read | ItemFlags.Write));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
        {
            if (!string.IsNullOrWhiteSpace(rootFolderName))
            {
                return Task.FromResult<IReadOnlyList<Item>>([
                    new Item(new ItemId(rootFolderName), rootFolderName, ItemKind.Folder, 0, null, ItemFlags.Read | ItemFlags.Write),
                ]);
            }

            return Task.FromResult<IReadOnlyList<Item>>([]);
        }

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
        {
            var prefix = (folder.Value ?? string.Empty).Trim('/');
            var items = _files
                .Where(kv => string.IsNullOrEmpty(prefix) || kv.Key.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
                .Select(kv => new Item(new ItemId(kv.Key), Path.GetFileName(kv.Key), ItemKind.File, kv.Value.LongLength, null, ItemFlags.Read | ItemFlags.Write))
                .ToArray();
            return Task.FromResult(new Page<Item>(items, null));
        }

        public Task<Item> Stat(ItemId id, CancellationToken ct = default)
            => Task.FromResult(new Item(id, id.Value, ItemKind.File, 0, null, ItemFlags.Read));

        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
        {
            var key = id.Value.TrimStart('/');
            var bytes = _files.TryGetValue(key, out var found) ? found : [];
            return Task.FromResult(new Content(bytes, "text/markdown", bytes.LongLength));
        }

        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
        {
            var folder = (plan.TargetFolder?.Value ?? string.Empty).Trim('/');
            var key = string.IsNullOrEmpty(folder) ? plan.Name! : $"{folder}/{plan.Name}";
            _files[key] = (plan.Inline ?? ReadOnlyMemory<byte>.Empty).ToArray();
            return Task.FromResult(new OperationId("mem-op-1"));
        }

        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
