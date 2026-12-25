using IntoChat.Software;

namespace IntoChat.Provisioning.Software;

public sealed record DiscoveredSoftware(SoftwareDescriptor Descriptor, string PackageDirectory);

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
