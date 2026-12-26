using IntoChat.Software.Files.Contracts;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Storage.Operations;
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

    [Given(@"""(.*)"" contains ""(.*)""")]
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

    public async ValueTask DisposeAsync()
    {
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

    private sealed class InMemoryStorageMount(string label, string kind) : IStorage
    {
        private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public void Put(string relativePath, byte[] bytes) => _files[relativePath.TrimStart('/')] = bytes;

        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor(label, kind, Quota.Unknown, ItemFlags.Read | ItemFlags.Write));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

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
