using IntoChat.Modules.AI.Memory;

namespace IntoChat.Memory;

internal sealed class LatticeMemoryScopeAuthorizer : IMemoryScopeAuthorizer
{
    public ValueTask<MemoryScopeAccess> AuthorizeReadAsync(
        string brainId, string? requestedScope, string? principalId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var scope = string.IsNullOrWhiteSpace(requestedScope) ? "owner" : requestedScope.Trim();
        if (string.Equals(scope, "owner", StringComparison.OrdinalIgnoreCase))
        {
            return ValueTask.FromResult(new MemoryScopeAccess([], RequireRedaction: false));
        }

        if (MemoryScope.TryParseKey(scope, out var parsed))
        {
            var allowed = ExpandLattice(parsed);
            return ValueTask.FromResult(new MemoryScopeAccess(allowed, RequireRedaction: false));
        }

        return ValueTask.FromResult(new MemoryScopeAccess(["owner", scope], RequireRedaction: false));
    }

    public ValueTask<bool> CanWriteAsync(
        string brainId, string scopeId, string? principalId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(!string.IsNullOrWhiteSpace(scopeId));
    }

    private static string[] ExpandLattice(MemoryScope scope)
    {
        if (scope.Kind == MemoryScope.Variant.Brain)
        {
            return ["owner", "memory"];
        }

        var lattice = scope.ReadLattice();
        var allowed = new List<string>(lattice.Length + 1);
        foreach (var entry in lattice)
        {
            if (entry.Kind == MemoryScope.Variant.Brain)
            {
                allowed.Add("owner");
                allowed.Add("memory");
            }
            else
            {
                allowed.Add(entry.ToString());
            }
        }

        return [.. allowed];
    }
}
