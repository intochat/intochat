namespace DigitalBrain.Capabilities.Storage;

public interface IStorageUpload
{
    Task<string> BeginUpload(WritePlan plan, CancellationToken ct = default);

    Task AppendUpload(string upload, long offset, byte[] bytes, CancellationToken ct = default);

    Task<ItemId> CommitUpload(string upload, long length, CancellationToken ct = default);

    Task AbortUpload(string upload, CancellationToken ct = default);
}
