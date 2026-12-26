using IntoChat.Secrets;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;

namespace IntoChat.Capabilities;

public sealed record PrivilegedGrant(CapabilityId Capability, string Member);

public sealed class PrivilegeDenied(string? scopeId, CapabilityId capability, string member)
    : UnauthorizedAccessException($"{capability}.{member} is privileged; scope '{scopeId ?? "(none)"}' has no grant for it.")
{
    public string? ScopeId { get; } = scopeId;
    public CapabilityId Capability { get; } = capability;
    public string Member { get; } = member;
}

public sealed class CapabilityPolicy
{
    private readonly Dictionary<string, HashSet<PrivilegedGrant>> _privileged = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _secrets = new(StringComparer.Ordinal);

    public CapabilityPolicy(IEnumerable<SoftwareDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        foreach (var descriptor in descriptors)
        {
            if (descriptor is null || string.IsNullOrWhiteSpace(descriptor.Id.Name)) { continue; }
            RegisterSecrets(descriptor.Id.Name, descriptor.Secrets);
            RegisterSecrets(descriptor.Id.FullName, descriptor.Secrets);
        }
    }

    public static CapabilityPolicy Empty { get; } = new([]);

    public bool IsPrivileged(string? scopeId, CapabilityId capability, string member)
        => !string.IsNullOrWhiteSpace(scopeId) && !string.IsNullOrWhiteSpace(member)
            && _privileged.TryGetValue(scopeId, out var grants) && grants.Contains(new PrivilegedGrant(capability, member));

    public bool DeclaresSecret(string? scopeId, string name)
    {
        if (string.IsNullOrWhiteSpace(scopeId) || string.IsNullOrWhiteSpace(name)) { return false; }
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        var declared = colon < 0 ? name : name[..colon];
        return declared.Length > 0 && _secrets.TryGetValue(scopeId, out var secrets) && secrets.Contains(declared);
    }

    public void RequirePrivileged(string? scopeId, CapabilityId capability, string member)
    {
        if (!IsPrivileged(scopeId, capability, member)) { throw new PrivilegeDenied(scopeId, capability, member); }
    }

    private void RegisterSecrets(string scopeId, IReadOnlyList<SecretDeclaration> declared)
    {
        if (string.IsNullOrWhiteSpace(scopeId) || declared.Count == 0) { return; }
        if (!_secrets.TryGetValue(scopeId, out var secrets)) { _secrets[scopeId] = secrets = new(StringComparer.Ordinal); }
        secrets.UnionWith(declared.Select(static secret => secret.Key));
    }
}
