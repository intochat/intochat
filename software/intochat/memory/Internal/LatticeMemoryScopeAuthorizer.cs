using IntoChat.Sdk.Memory;

namespace IntoChat.Software.Memory.Internal;

internal sealed class LatticeMemoryScopeAuthorizer : IMemoryScopeAuthorizer
{
    public ValueTask<MemoryScopeAccess> AuthorizeReadAsync(
        string brainId, string? requestedScope, string? principalId, CancellationToken ct = default)
    {
        var scope = MemoryScope.FromMethodScope(requestedScope);
        var allowed = scope.Kind is MemoryScope.Variant.Space or MemoryScope.Variant.App or MemoryScope.Variant.Pack
            ? [scope.ToString()]
            : scope.ReadLattice().Select(s => s.ToString()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return ValueTask.FromResult(new MemoryScopeAccess(allowed, RequireRedaction: false));
    }

    public ValueTask<bool> CanWriteAsync(
        string brainId, string scopeId, string? principalId, CancellationToken ct = default)
        => ValueTask.FromResult(true);
}
