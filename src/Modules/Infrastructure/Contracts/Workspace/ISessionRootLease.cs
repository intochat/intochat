namespace IntoChat.OS.Modules.Infrastructure.Workspace;

public sealed record SessionRootLeaseEntry(
    string BrainId,
    string ConversationId,
    string RootPath,
    bool ReadOnly,
    bool SingleUse,
    DateTimeOffset GrantedAt);

public interface ISessionRootLease
{
    Task GrantOnceAsync(string brainId, string conversationId, string path, CancellationToken cancellationToken = default);

    Task GrantSessionAsync(string brainId, string conversationId, string path, CancellationToken cancellationToken = default);

    bool HasActiveLease(string brainId, string conversationId, string path, bool writeAccess = false);

    IReadOnlyList<string> GetActiveRoots(string brainId, string conversationId);

    IReadOnlyList<string> GetWritableRoots(string brainId, string conversationId);

    bool TryConsumeOnceLease(string brainId, string conversationId, string path);

    Task RevokeSessionLeasesAsync(string brainId, string conversationId, CancellationToken cancellationToken = default);
}
