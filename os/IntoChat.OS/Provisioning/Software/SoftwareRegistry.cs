using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Options;

namespace IntoChat.Provisioning.Software;

public sealed class SoftwareRegistry : ISoftwareRegistry
{
    private readonly IReadOnlyList<DiscoveredSoftware> _all;
    private readonly IReadOnlyDictionary<SoftwareId, SoftwareDescriptor> _byId;

    public SoftwareRegistry(
        IOptions<SoftwareRegistryOptions> options,
        SovereignHome home,
        IReadOnlyDictionary<SoftwareId, SoftwareOverride>? overrides = null)
    {
        ArgumentNullException.ThrowIfNull(home);
        var root = !string.IsNullOrWhiteSpace(options.Value.SoftwareRoot)
            ? options.Value.SoftwareRoot
            : ResolveDefaultRoot(home);
        _all = SoftwareCatalog.Discover(root, overrides);
        _byId = _all.ToDictionary(static item => item.Descriptor.Id, static item => item.Descriptor);
    }

    public IReadOnlyList<DiscoveredSoftware> All => _all;

    public bool IsEnabled(SoftwareId id) => _byId.ContainsKey(id);

    public SoftwareDescriptor? Find(SoftwareId id) => _byId.TryGetValue(id, out var descriptor) ? descriptor : null;

    private static string ResolveDefaultRoot(SovereignHome home)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "software");
            if (Directory.Exists(candidate)) { return candidate; }
        }

        return Path.Combine(home.RootPath, "software");
    }
}
