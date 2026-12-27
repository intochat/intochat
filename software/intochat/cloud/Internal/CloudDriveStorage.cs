using IntoChat.Software.Cloud.Contracts;
using IntoChat.Sdk.Storage;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace IntoChat.Software.Cloud.Internal;

[GenerateSerializer]
internal sealed class CloudDriveMountState
{
    [Id(0)] public Dictionary<string, CloudFileEntry> Index { get; set; } = new(StringComparer.Ordinal);
    [Id(1)] public Dictionary<string, byte[]> Blobs { get; set; } = new(StringComparer.Ordinal);
    [Id(2)] public Quota Quota { get; set; } = Quota.Unknown;
}

[GrainType(ICloudDriveStorage.TypeName)]
internal sealed class CloudDriveStorage(
    [PersistentState("cloud-drive", "brain-state")] IPersistentState<CloudDriveMountState> state,
    CloudStorageHttpClient cloudHttp)
    : Neuron<CloudDriveMountState>(state), ICloudDriveStorage
{
    public Task<StorageDescriptor> Describe(CancellationToken ct = default)
        => Task.FromResult(new StorageDescriptor(
            "IntoChat Cloud",
            "intochat.cloud",
            State.Quota,
            ItemFlags.Read | ItemFlags.Write | ItemFlags.Search | ItemFlags.CloudOnly));

    public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<Item>>([
            new Item(new ItemId("cloud"), "IntoChat Cloud", ItemKind.Folder, null, null, ItemFlags.Read | ItemFlags.Write | ItemFlags.CloudOnly),
        ]);

    public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
    {
        var items = State.Index.Values
            .Select(e => new Item(new ItemId(e.RelativePath), Path.GetFileName(e.RelativePath), ItemKind.File, e.SizeBytes, null, ItemFlags.Read | ItemFlags.Write | ItemFlags.CloudOnly))
            .ToArray();
        return Task.FromResult(new Page<Item>(items, null));
    }

    public Task<Item> Stat(ItemId id, CancellationToken ct = default)
    {
        if (!State.Index.TryGetValue(id.Value.TrimStart('/'), out var entry))
        {
            throw new FileNotFoundException($"Cloud item '{id.Value}' not found.");
        }

        return Task.FromResult(new Item(id, Path.GetFileName(entry.RelativePath), ItemKind.File, entry.SizeBytes, null, ItemFlags.Read | ItemFlags.Write | ItemFlags.CloudOnly));
    }

    public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
    {
        var key = id.Value.TrimStart('/');
        if (!State.Index.TryGetValue(key, out var entry) || !State.Blobs.TryGetValue(key, out var bytes))
        {
            throw new FileNotFoundException($"Cloud item '{id.Value}' not found.");
        }

        if (bytes.Length > 0)
        {
            IntoChatTelemetry.StorageIoBytes.Add(bytes.Length, new KeyValuePair<string, object?>("source", "cloud"));
        }

        return Task.FromResult(new Content(bytes, entry.MediaType, bytes.LongLength));
    }

    public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
        => List(new ItemId("cloud"), new ListQuery(), ct);

    public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<Item>>([]);

    public async Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
    {
        var folder = plan.TargetFolder?.Value.Trim('/') ?? string.Empty;
        var fileName = plan.Name ?? plan.Source?.Value ?? "untitled";
        var normalized = string.IsNullOrEmpty(folder) ? fileName : $"{folder}/{fileName}";
        var bytes = (plan.Inline ?? ReadOnlyMemory<byte>.Empty).ToArray();
        if (bytes.Length > 0)
        {
            IntoChatTelemetry.StorageIoBytes.Add(bytes.Length, new KeyValuePair<string, object?>("source", "cloud"));
        }
        var cid = await cloudHttp.ComputeShardCidAsync(bytes, ct);
        const string mediaType = "application/octet-stream";

        State.Index[normalized] = new CloudFileEntry(normalized, cid, mediaType, bytes.Length);
        State.Blobs[normalized] = bytes;
        await Store(State);

        var signal = new StorageItemChanged(
            StorageUri.For("cloud", normalized),
            ItemKind.File,
            StorageChangeKind.Modified,
            Clock.GetUtcNow());
        await Emit(signal, ct);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            await sink.PublishAsync(Id, signal, ephemeral: false, ct);
        }

        return new OperationId($"cloud-op-{normalized}");
    }

    public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
        => throw new NotSupportedException("Use Read for buffered cloud reads.");

    public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
        => throw new NotSupportedException("Use Write for buffered cloud writes.");

    public Task<CloudFileEntry?> GetEntryAsync(string relativePath, CancellationToken ct = default)
        => Task.FromResult(State.Index.TryGetValue(relativePath.TrimStart('/'), out var entry) ? entry : null);
}

[GrainType(ICloudIntegrationBroker.TypeName)]
internal sealed class CloudIntegrationBroker : Neuron, ICloudIntegrationBroker
{
    private static readonly string[] Providers = ["github", "linear", "google-drive", "gmail", "salesforce"];

    public Task<string[]> SupportedProvidersAsync(CancellationToken ct = default)
        => Task.FromResult(Providers);
}
