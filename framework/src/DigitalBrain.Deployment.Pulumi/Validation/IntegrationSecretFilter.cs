namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Enforces strict container-role secret isolation so scoped secrets
/// (<see cref="TargetAppScope.AppOnly"/>, <see cref="TargetAppScope.ControlPlaneOnly"/>,
/// <see cref="TargetAppScope.SandboxOnly"/>, <see cref="TargetAppScope.DevBoxOnly"/>) are only attached
/// to matching container roles.
/// </summary>
public static class IntegrationSecretFilter
{
    /// <summary>
    /// Resolves a container role name (such as <c>os</c>, <c>app</c>, <c>kernel</c>, <c>sandbox</c>,
    /// <c>devbox</c>, or <c>cloud</c>) into its effective <see cref="TargetAppScope"/>.
    /// Fails closed to <see cref="TargetAppScope.Shared"/> for unrecognized roles.
    /// </summary>
    public static TargetAppScope ResolveTargetScope(string containerRole)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerRole);
        var normalized = containerRole.Trim();

        if (string.Equals(normalized, "sandbox", StringComparison.OrdinalIgnoreCase))
        {
            return TargetAppScope.SandboxOnly;
        }

        if (string.Equals(normalized, "devbox", StringComparison.OrdinalIgnoreCase))
        {
            return TargetAppScope.DevBoxOnly;
        }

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

    /// <summary>
    /// Returns <see langword="true"/> if an item with <paramref name="itemScope"/> may be emitted into
    /// a container targeting <paramref name="targetScope"/>.
    /// </summary>
    public static bool IsAllowed(TargetAppScope itemScope, TargetAppScope targetScope)
    {
        if (targetScope is TargetAppScope.SandboxOnly or TargetAppScope.DevBoxOnly)
        {
            return itemScope == targetScope;
        }

        if (targetScope == TargetAppScope.Shared)
        {
            return itemScope == TargetAppScope.Shared;
        }

        return itemScope == TargetAppScope.Shared || itemScope == targetScope;
    }

    /// <summary>
    /// Returns <see langword="true"/> if an item with <paramref name="itemScope"/> may be emitted into
    /// the specified <paramref name="containerRole"/>.
    /// </summary>
    public static bool IsAllowed(TargetAppScope itemScope, string containerRole)
        => IsAllowed(itemScope, ResolveTargetScope(containerRole));

    /// <summary>
    /// Filters arbitrary scoped items for <paramref name="targetScope"/>.
    /// </summary>
    public static IReadOnlyList<T> FilterByScope<T>(
        IEnumerable<T> items,
        Func<T, TargetAppScope> scopeSelector,
        TargetAppScope targetScope)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(scopeSelector);

        var filtered = new List<T>();
        foreach (var item in items)
        {
            if (IsAllowed(scopeSelector(item), targetScope))
            {
                filtered.Add(item);
            }
        }

        return filtered;
    }

    /// <summary>
    /// Filters arbitrary scoped items for <paramref name="containerRole"/>.
    /// </summary>
    public static IReadOnlyList<T> FilterByRole<T>(
        IEnumerable<T> items,
        Func<T, TargetAppScope> scopeSelector,
        string containerRole)
        => FilterByScope(items, scopeSelector, ResolveTargetScope(containerRole));

    /// <summary>
    /// Filters Key Vault secret references for <paramref name="targetScope"/>.
    /// </summary>
    public static IReadOnlyList<ContainerSecretReference> FilterSecrets(
        IEnumerable<ContainerSecretReference> secrets,
        TargetAppScope targetScope)
        => FilterByScope(secrets, static s => s.Scope, targetScope);

    /// <summary>
    /// Filters Key Vault secret references for <paramref name="containerRole"/>.
    /// </summary>
    public static IReadOnlyList<ContainerSecretReference> FilterSecrets(
        IEnumerable<ContainerSecretReference> secrets,
        string containerRole)
        => FilterByRole(secrets, static s => s.Scope, containerRole);

    /// <summary>
    /// Filters integration requirements for <paramref name="targetScope"/>.
    /// </summary>
    public static IReadOnlyList<IntegrationRequirement> FilterRequirements(
        IEnumerable<IntegrationRequirement> requirements,
        TargetAppScope targetScope)
        => FilterByScope(requirements, static r => r.Scope, targetScope);

    /// <summary>
    /// Filters integration requirements for <paramref name="containerRole"/>.
    /// </summary>
    public static IReadOnlyList<IntegrationRequirement> FilterRequirements(
        IEnumerable<IntegrationRequirement> requirements,
        string containerRole)
        => FilterByRole(requirements, static r => r.Scope, containerRole);
}
