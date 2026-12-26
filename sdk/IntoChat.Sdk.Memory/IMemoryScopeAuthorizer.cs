namespace IntoChat.Sdk.Memory;

[GenerateSerializer, Alias("memory.scope-access")]
public sealed record MemoryScopeAccess(
    [property: Id(0)] string[] AllowedScopes,
    [property: Id(1)] bool RequireRedaction);

public interface IMemoryScopeAuthorizer
{
    ValueTask<MemoryScopeAccess> AuthorizeReadAsync(
        string brainId, string? requestedScope, string? principalId, CancellationToken ct = default);

    ValueTask<bool> CanWriteAsync(
        string brainId, string scopeId, string? principalId, CancellationToken ct = default);
}
