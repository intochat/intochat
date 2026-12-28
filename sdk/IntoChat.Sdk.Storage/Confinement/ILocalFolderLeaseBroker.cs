namespace IntoChat.Sdk.Storage.Confinement;

public interface ILocalFolderLeaseBroker
{
    Task<string[]> ListRootsAsync(BrainId brain, CancellationToken ct = default);

    Task AllowRootAsync(BrainId brain, string folderPath, CancellationToken ct = default);

    Task RevokeRootAsync(BrainId brain, string folderPath, CancellationToken ct = default);

    Task GrantSessionLeaseAsync(BrainId brain, string conversationId, string path, bool readOnly = false, CancellationToken ct = default);

    Task<string> AuthorizePathAsync(BrainId brain, string? conversationId, string path, bool writeAccess, CancellationToken ct = default);
}
