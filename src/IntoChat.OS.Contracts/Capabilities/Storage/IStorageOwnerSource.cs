using IntoChat.OS.Operations;

namespace IntoChat.OS.Capabilities.Storage;

public delegate Task<CapabilityConnection<IStorage>> StorageOwner(ItemId item, CancellationToken ct);

public delegate Task<OperationResult> StorageWriteResult(IStorage storage, OperationId operation, CancellationToken ct);

public interface IStorageOwnerSource
{
    StorageOwner For(BrainId brain, string origin);
}
