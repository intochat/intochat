using DigitalBrain.Capabilities;

namespace DigitalBrain.Modules;

public sealed class ModuleDeclarations
{
    private readonly Dictionary<string, HashSet<PrivilegedGrant>> _privileged = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _secrets = new(StringComparer.Ordinal);

    public ModuleDeclarations(IEnumerable<ModuleManifest> manifests)
    {
        ArgumentNullException.ThrowIfNull(manifests);
        foreach (var manifest in manifests)
        {
            if (string.IsNullOrWhiteSpace(manifest?.Id)) { continue; }
            if (!_privileged.TryGetValue(manifest.Id, out var grants)) { _privileged[manifest.Id] = grants = []; }
            grants.UnionWith(manifest.Privileged);
            if (!_secrets.TryGetValue(manifest.Id, out var secrets)) { _secrets[manifest.Id] = secrets = new(StringComparer.Ordinal); }
            secrets.UnionWith(manifest.Secrets.Select(secret => secret.Name));
        }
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
