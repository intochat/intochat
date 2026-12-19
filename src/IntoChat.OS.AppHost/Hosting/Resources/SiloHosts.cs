using Aspire.Hosting.ApplicationModel;

namespace IntoChat.OS.Aspire.Hosting;

internal sealed record BrainSiloAnnotation(IntoChatOSBuilder Brain) : IResourceAnnotation;

public static class SiloHosts
{
    public const string HttpEndpointName = "http";
    public const string SiloEndpointName = "orleans-silo";

    public static IReadOnlyList<IResource> Find(IEnumerable<IResource> resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        return [.. resources.Where(IsSiloHost)];
    }

    public static IntoChatOSBuilder BrainOf(IResource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        var references = resource.Annotations.OfType<BrainSiloAnnotation>().ToArray();
        return references.Length == 1
            ? references[0].Brain
            : throw new InvalidOperationException($"Resource '{resource.Name}' must reference exactly one brain.");
    }

    public static IResource Select(IEnumerable<IResource> resources, string? serverName = null)
    {
        var hosts = Find(resources).Where(r => serverName is null || r.Name == serverName).ToArray();
        return hosts.Length == 1
            ? hosts[0]
            : throw new InvalidOperationException($"Expected exactly one silo host{(serverName is null ? "" : $" named '{serverName}'")}, found {hosts.Length}.");
    }

    public static bool IsSiloHost(IResource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        return resource.Annotations.OfType<BrainSiloAnnotation>().Any();
    }
}
