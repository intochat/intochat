using Google.Software.Drive.Contracts;
using IntoChat.Sdk.Storage;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace Google.Software.Drive.Internal;

[GrainType(IGoogleDriveStorage.TypeName)]
internal sealed class GoogleDriveStorage(
    [PersistentState("gdrive-mount", "brain-state")] IPersistentState<GoogleDriveMountState> state,
    GoogleDriveApiClient api) : Neuron<GoogleDriveMountState>(state), IGoogleDriveStorage
{
    public Task<StorageDescriptor> Describe(CancellationToken ct = default)
        => Task.FromResult(new StorageDescriptor(
            "Google Drive",
            "google.drive",
            State.Quota,
            ItemFlags.Read | ItemFlags.Write | ItemFlags.Search | ItemFlags.CloudOnly));

    public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
        => api.ListRootsAsync(ct);

    public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
        => api.ListChildrenAsync(folder, query, ct);

    public Task<Item> Stat(ItemId id, CancellationToken ct = default)
        => api.StatAsync(id, ct);

    public async Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
    {
        var content = await api.ReadBytesAsync(id, range, ct);
        if (content.Bytes.Length > 0)
        {
            IntoChatTelemetry.StorageIoBytes.Add(content.Bytes.Length, new KeyValuePair<string, object?>("source", "gdrive"));
        }

        return content;
    }

    public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
        => api.SearchAsync(query, ct);

    public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
        => api.GetAncestorsAsync(id, ct);

    public async Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
    {
        var (opId, item) = await api.ExecuteWriteAsync(plan, ct);
        if (plan.Inline is { Length: > 0 } payload)
        {
            IntoChatTelemetry.StorageIoBytes.Add(payload.Length, new KeyValuePair<string, object?>("source", "gdrive"));
        }
        var signal = new StorageItemChanged(
            StorageUri.For("gdrive", item.Id.Value),
            item.Kind,
            StorageChangeKind.Modified,
            Clock.GetUtcNow());
        await Emit(signal, ct);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            await sink.PublishAsync(Id, signal, ephemeral: false, ct);
        }

        return opId;
    }

    public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
        => api.OpenReadStreamAsync(item, range, ct);

    public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
        => api.OpenWriteStreamAsync(plan, ct);
}
