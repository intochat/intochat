using IntoChat.Software;

namespace IntoChat.Provisioning.Software;

public sealed record DiscoveredSoftware(SoftwareDescriptor Descriptor, string PackageDirectory);

public static class SoftwareCatalog
{
    public const string ManifestFileName = "package.manifest.json";

    public static IReadOnlyList<DiscoveredSoftware> Discover(
        string rootDirectory,
        IReadOnlyDictionary<SoftwareId, SoftwareOverride>? overrides = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        if (!Directory.Exists(rootDirectory))
        {
            return [];
        }

        var results = new List<DiscoveredSoftware>();
        foreach (var path in Directory.EnumerateFiles(rootDirectory, ManifestFileName, SearchOption.AllDirectories))
        {
            var descriptor = SoftwareManifestCodec.DeserializeDescriptor(File.ReadAllBytes(path));
            if (overrides?.TryGetValue(descriptor.Id, out var @override) == true)
            {
                if (!@override.Enabled)
                {
                    continue;
                }

                descriptor = SoftwareManifestCodec.ApplyOverride(descriptor, @override);
            }

            results.Add(new DiscoveredSoftware(descriptor, Path.GetDirectoryName(path) ?? rootDirectory));
        }

        return [.. results.OrderBy(static item => item.Descriptor.Id.FullName, StringComparer.Ordinal)];
    }
}
