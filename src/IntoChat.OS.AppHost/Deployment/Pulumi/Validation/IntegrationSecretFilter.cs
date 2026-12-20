namespace DigitalBrain.Deployment.Pulumi;

public static class IntegrationSecretFilter
{
    public static TargetAppScope ResolveTargetScope(string containerRole)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerRole);
        var normalized = containerRole.Trim();
        if (string.Equals(normalized, "sandbox", StringComparison.OrdinalIgnoreCase)) { return TargetAppScope.SandboxOnly; }
        if (string.Equals(normalized, "devbox", StringComparison.OrdinalIgnoreCase)) { return TargetAppScope.DevBoxOnly; }
        if (string.Equals(normalized, "cloud", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "control-plane", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "controlplane", StringComparison.OrdinalIgnoreCase))
        {
            return TargetAppScope.ControlPlaneOnly;
        }
        if (string.Equals(normalized, "os", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "app", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "kernel", StringComparison.OrdinalIgnoreCase))
        {
            return TargetAppScope.AppOnly;
        }
        return TargetAppScope.Shared;
    }

    public static bool IsAllowed(TargetAppScope itemScope, TargetAppScope targetScope)
    {
        if (targetScope is TargetAppScope.SandboxOnly or TargetAppScope.DevBoxOnly) { return itemScope == targetScope; }
        if (targetScope == TargetAppScope.Shared) { return itemScope == TargetAppScope.Shared; }
        return itemScope == TargetAppScope.Shared || itemScope == targetScope;
    }

    public static bool IsAllowed(TargetAppScope itemScope, string containerRole)
        => IsAllowed(itemScope, ResolveTargetScope(containerRole));

    public static IReadOnlyList<T> FilterByScope<T>(IEnumerable<T> items, Func<T, TargetAppScope> scopeSelector, TargetAppScope targetScope)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(scopeSelector);
        var filtered = new List<T>();
        foreach (var item in items)
        {
            if (IsAllowed(scopeSelector(item), targetScope)) { filtered.Add(item); }
        }
        return filtered;
    }

    public static IReadOnlyList<T> FilterByRole<T>(IEnumerable<T> items, Func<T, TargetAppScope> scopeSelector, string containerRole)
        => FilterByScope(items, scopeSelector, ResolveTargetScope(containerRole));

    public static IReadOnlyList<ContainerSecretReference> FilterSecrets(IEnumerable<ContainerSecretReference> secrets, TargetAppScope targetScope)
        => FilterByScope(secrets, static s => s.Scope, targetScope);

    public static IReadOnlyList<ContainerSecretReference> FilterSecrets(IEnumerable<ContainerSecretReference> secrets, string containerRole)
        => FilterByRole(secrets, static s => s.Scope, containerRole);

    public static IReadOnlyList<IntegrationRequirement> FilterRequirements(IEnumerable<IntegrationRequirement> requirements, TargetAppScope targetScope)
        => FilterByScope(requirements, static r => r.Scope, targetScope);

    public static IReadOnlyList<IntegrationRequirement> FilterRequirements(IEnumerable<IntegrationRequirement> requirements, string containerRole)
        => FilterByRole(requirements, static r => r.Scope, containerRole);
}
