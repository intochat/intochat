using IntoChat.Sdk.Storage.Operations;

namespace IntoChat.Sdk.Storage;

public delegate Task<StorageMount> StorageOwner(ItemId item, CancellationToken ct);

public delegate Task<OperationResult> StorageWriteResult(IStorage storage, OperationId operation, CancellationToken ct);

public interface IStorageOwnerSource
{
    StorageOwner For(BrainId brain, string origin);
}
