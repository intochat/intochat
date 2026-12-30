namespace IntoChat.Sdk.Storage.Confinement;

public enum LocalAccessScope
{
    FullLocal = 0,
    SelectedFolders = 1,
}

public interface ILocalFolderLeaseBroker
{
    Task<LocalAccessScope> GetScopeAsync(BrainId brain, CancellationToken ct = default)
        => Task.FromResult(LocalAccessScope.FullLocal);

    Task SetScopeAsync(BrainId brain, LocalAccessScope scope, CancellationToken ct = default)
        => Task.CompletedTask;

    Task<string[]> ListRootsAsync(BrainId brain, CancellationToken ct = default);

    Task AllowRootAsync(BrainId brain, string folderPath, CancellationToken ct = default);

    Task RevokeRootAsync(BrainId brain, string folderPath, CancellationToken ct = default);

    Task GrantSessionLeaseAsync(BrainId brain, string conversationId, string path, bool readOnly = false, CancellationToken ct = default);

    Task<string> AuthorizePathAsync(BrainId brain, string? conversationId, string path, bool writeAccess, CancellationToken ct = default);
}
