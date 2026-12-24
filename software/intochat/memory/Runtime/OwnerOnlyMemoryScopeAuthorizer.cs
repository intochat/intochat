namespace IntoChat.Memory;

internal sealed class OwnerOnlyMemoryScopeAuthorizer : IMemoryScopeAuthorizer
{
    public ValueTask<MemoryScopeAccess> AuthorizeReadAsync(
        string brainId, string? requestedScope, string? principalId, CancellationToken ct = default)
    {
        var scope = string.IsNullOrWhiteSpace(requestedScope) ? "owner" : requestedScope.Trim();
        string[] allowed = string.Equals(scope, "owner", StringComparison.OrdinalIgnoreCase)
            ? []
            : ["owner", scope];
        return ValueTask.FromResult(new MemoryScopeAccess(allowed, RequireRedaction: false));
    }

    public ValueTask<bool> CanWriteAsync(
        string brainId, string scopeId, string? principalId, CancellationToken ct = default)
        => ValueTask.FromResult(true);
}
