using IntoChat.Software;
using Microsoft.Extensions.Options;

namespace IntoChat.Provisioning.Software;

public sealed class SoftwareRegistryOptions
{
    public string? SoftwareRoot { get; set; }
}

public interface ISoftwareRegistry
{
    IReadOnlyList<DiscoveredSoftware> All { get; }
    bool IsEnabled(SoftwareId id);
    SoftwareDescriptor? Find(SoftwareId id);
}

public sealed class SoftwareRegistry : ISoftwareRegistry
{
    private readonly IReadOnlyList<DiscoveredSoftware> _all;
    private readonly IReadOnlyDictionary<SoftwareId, SoftwareDescriptor> _byId;

    public SoftwareRegistry(
        IOptions<SoftwareRegistryOptions> options,
        IReadOnlyDictionary<SoftwareId, SoftwareOverride>? overrides = null)
    {
        var root = !string.IsNullOrWhiteSpace(options.Value.SoftwareRoot)
            ? options.Value.SoftwareRoot
            : ResolveDefaultRoot();
        _all = SoftwareCatalog.Discover(root, overrides);
        _byId = _all.ToDictionary(static item => item.Descriptor.Id, static item => item.Descriptor);
    }

    public IReadOnlyList<DiscoveredSoftware> All => _all;

    public bool IsEnabled(SoftwareId id) => _byId.ContainsKey(id);

    public SoftwareDescriptor? Find(SoftwareId id) => _byId.TryGetValue(id, out var descriptor) ? descriptor : null;

    private static string ResolveDefaultRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "software");
            if (Directory.Exists(candidate)) { return candidate; }
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "software");
    }
}
