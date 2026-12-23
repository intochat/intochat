using IntoChat.Provisioning.Software;
using IntoChat.Software;

namespace IntoChat.Aspire.Hosting;

public static class AspireSoftwareProjector
{
    public static IResourceBuilder<ContainerResource> AddSoftwareContainer(
        this IDistributedApplicationBuilder builder,
        SoftwareDescriptor software,
        string? resourceName = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(software);
        ArgumentException.ThrowIfNullOrWhiteSpace(software.OciImage);

        var (image, tag) = SplitImageAndTag(software.OciImage);
        var hosting = software.Hosting ?? new SoftwareHosting();
        var name = string.IsNullOrWhiteSpace(resourceName)
            ? (string.IsNullOrWhiteSpace(hosting.ResourceName) ? software.Id.Name : hosting.ResourceName)
            : resourceName;

        var container = builder.AddContainer(name, image, tag)
            .WithImagePullPolicy(ImagePullPolicy.Missing);

        ApplyHosting(container, hosting, extraEnvironment);
        return container;
    }

    public static IResourceBuilder<ContainerResource> AddSoftwareFromPackage<TSoftware>(
        this IDistributedApplicationBuilder builder,
        string? resourceName = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
        where TSoftware : ISoftware
    {
        var descriptor = TSoftware.Descriptor;
        return builder.TryAddSoftwareContainerFromCatalog(descriptor.Id, resourceName: resourceName, extraEnvironment: extraEnvironment)
            ?? builder.AddSoftwareContainer(descriptor, resourceName, extraEnvironment);
    }

    public static IResourceBuilder<ContainerResource>? TryAddSoftwareContainerFromCatalog(
        this IDistributedApplicationBuilder builder,
        SoftwareId id,
        string? softwareRoot = null,
        string? resourceName = null,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
    {
        var root = softwareRoot ?? ResolveSoftwareRoot();
        var match = SoftwareCatalog.Discover(root).FirstOrDefault(item => item.Descriptor.Id == id);
        return match?.Descriptor.OciImage is { Length: > 0 }
            ? builder.AddSoftwareContainer(match.Descriptor, resourceName, extraEnvironment)
            : null;
    }

    private static void ApplyHosting(
        IResourceBuilder<ContainerResource> container,
        SoftwareHosting hosting,
        IReadOnlyDictionary<string, string>? extraEnvironment)
    {
        if (hosting.ExplicitStart) { _ = container.WithExplicitStart(); }
        if (!string.IsNullOrWhiteSpace(hosting.IconName)) { _ = container.WithIconName(hosting.IconName); }
        if (hosting.Arguments is { Count: > 0 } args) { _ = container.WithArgs([.. args]); }

        foreach (var ep in hosting.Endpoints ?? [])
        {
            _ = container.WithHttpEndpoint(port: ep.HostPort, targetPort: ep.TargetPort, name: ep.Name);
        }

        foreach (var vol in hosting.Volumes ?? [])
        {
            _ = container.WithVolume(vol.Name, vol.TargetPath, vol.ReadOnly);
        }

        foreach (var mount in hosting.BindMounts ?? [])
        {
            _ = container.WithBindMount(mount.SourcePath, mount.TargetPath, mount.ReadOnly);
        }

        if (hosting.MountLinuxCgroup && OperatingSystem.IsLinux())
        {
            _ = container.WithVolume("/sys/fs/cgroup", "/sys/fs/cgroup");
        }

        ApplyEnvironment(container, hosting.Environment, extraEnvironment);
        if (hosting.ContainerRuntimeArgs is { Count: > 0 } rtArgs)
        {
            _ = container.WithContainerRuntimeArgs([.. rtArgs]);
        }
    }

    private static void ApplyEnvironment(
        IResourceBuilder<ContainerResource> container,
        IReadOnlyDictionary<string, string>? baseEnv,
        IReadOnlyDictionary<string, string>? extraEnv)
    {
        if (baseEnv is not null)
        {
            foreach (var (key, value) in baseEnv) { _ = container.WithEnvironment(key, value); }
        }

        if (extraEnv is not null)
        {
            foreach (var (key, value) in extraEnv) { _ = container.WithEnvironment(key, value); }
        }
    }

    private static (string Image, string Tag) SplitImageAndTag(string ociImage)
    {
        var trimmed = ociImage.Trim();
        var lastSlash = trimmed.LastIndexOf('/');
        var lastColon = trimmed.LastIndexOf(':');
        return lastColon > lastSlash
            ? (trimmed[..lastColon], trimmed[(lastColon + 1)..])
            : (trimmed, "latest");
    }

    private static string ResolveSoftwareRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "software");
            if (Directory.Exists(candidate)) { return candidate; }
            dir = dir.Parent;
        }

        return Path.Combine(Environment.CurrentDirectory, "software");
    }
}
