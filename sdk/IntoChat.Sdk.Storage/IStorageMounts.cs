namespace IntoChat.Sdk.Storage;

public interface IStorageMounts
{
    Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default);
}

public sealed record StorageMount(
    string ConnectionKey,
    string Label,
    IStorage Storage,
    StorageSourceKind SourceKind = StorageSourceKind.Workspace);

public static class StorageMountsExtensions
{
    public static async Task<IStorage?> TryGetWorkspaceAsync(this IStorageMounts mounts, BrainId brain, CancellationToken ct = default)
    {
        var list = await mounts.ListAsync(brain, ct).ConfigureAwait(false);
        return list.FirstOrDefault(c =>
            c.ConnectionKey.StartsWith($"{brain.Value}/local-cloud/", StringComparison.Ordinal))?.Storage;
    }
}
