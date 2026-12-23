using DigitalBrain;

namespace IntoChat.Capabilities.Storage;

public interface IStorageMounts
{
    Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default);
}

public sealed record StorageMount(string ConnectionKey, string Label, IStorage Storage);
