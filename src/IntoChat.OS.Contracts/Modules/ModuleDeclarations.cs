using IntoChat.OS.Capabilities;

namespace IntoChat.OS.Modules;

public sealed class ModuleDeclarations
{
    private readonly Dictionary<string, HashSet<PrivilegedGrant>> _privileged = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _secrets = new(StringComparer.Ordinal);

    public ModuleDeclarations(IEnumerable<ModuleDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        foreach (var descriptor in descriptors)
        {
            if (descriptor is null || string.IsNullOrWhiteSpace(descriptor.Id.Value)) { continue; }
            RegisterGrants(descriptor.Id.Value, descriptor.Privileged);
            RegisterSecrets(descriptor.Id.Value, descriptor.Secrets);
            foreach (var subId in descriptor.SubModuleIds)
            {
                RegisterGrants(subId, descriptor.Privileged);
                RegisterSecrets(subId, descriptor.Secrets);
            }
            foreach (var (scopeId, scoped) in descriptor.ScopedSecrets)
            {
                RegisterSecrets(scopeId, scoped);
            }
        }
    }

    private void RegisterGrants(string moduleId, IReadOnlyList<PrivilegedGrant> privileged)
    {
        if (string.IsNullOrWhiteSpace(moduleId) || privileged.Count == 0) { return; }
        if (!_privileged.TryGetValue(moduleId, out var grants)) { _privileged[moduleId] = grants = []; }
        grants.UnionWith(privileged);
    }

    private void RegisterSecrets(string moduleId, IReadOnlyList<Secret> declared)
    {
        if (string.IsNullOrWhiteSpace(moduleId) || declared.Count == 0) { return; }
        if (!_secrets.TryGetValue(moduleId, out var secrets)) { _secrets[moduleId] = secrets = new(StringComparer.Ordinal); }
        secrets.UnionWith(declared.Select(static secret => secret.Name));
    }

    public static ModuleDeclarations None { get; } = new([]);

    public bool IsPrivileged(string? moduleId, CapabilityId capability, string member)
        => !string.IsNullOrWhiteSpace(moduleId) && !string.IsNullOrWhiteSpace(member)
            && _privileged.TryGetValue(moduleId, out var grants) && grants.Contains(new PrivilegedGrant(capability, member));

    public bool DeclaresSecret(string? moduleId, string name)
    {
        if (string.IsNullOrWhiteSpace(moduleId) || string.IsNullOrWhiteSpace(name)) { return false; }
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        var declared = colon < 0 ? name : name[..colon];
        return declared.Length > 0 && _secrets.TryGetValue(moduleId, out var secrets) && secrets.Contains(declared);
    }

    public void RequirePrivileged(string? moduleId, CapabilityId capability, string member)
    {
        if (!IsPrivileged(moduleId, capability, member)) { throw new PrivilegeDenied(moduleId, capability, member); }
    }
}
