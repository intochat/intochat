using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Sandbox.Hosting;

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
