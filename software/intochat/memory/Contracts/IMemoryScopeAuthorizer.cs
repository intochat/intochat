namespace IntoChat.Memory;

public sealed record MemoryScopeAccess(string[] AllowedScopes, bool RequireRedaction);

public interface IMemoryScopeAuthorizer
{
    ValueTask<MemoryScopeAccess> AuthorizeReadAsync(
        string brainId, string? requestedScope, string? principalId, CancellationToken ct = default);

    ValueTask<bool> CanWriteAsync(
        string brainId, string scopeId, string? principalId, CancellationToken ct = default);
}
