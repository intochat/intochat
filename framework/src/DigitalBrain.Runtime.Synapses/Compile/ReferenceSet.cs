using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
#if !DIGITALBRAIN_AOT
using Microsoft.CodeAnalysis;
#endif

namespace DigitalBrain.Runtime.Synapses;

public sealed class ReferenceSet
{
    private static readonly Lazy<ReferenceSet> Default = new(Build);

#if DIGITALBRAIN_AOT
    internal ReferenceSet()
    {
        Fingerprint = string.Empty;
        ContractAbiHash = string.Empty;
    }
#else
    internal ReferenceSet(IReadOnlyList<MetadataReference> references)
    {
        ArgumentNullException.ThrowIfNull(references);
        References = references;
        var paths = references
            .Select(reference => ((PortableExecutableReference)reference).FilePath!)
            .ToArray();
        var identities = paths
            .Select(path => AssemblyName.GetAssemblyName(path))
            .Select(name => $"{name.Name}|{name.Version}")
            .Order(StringComparer.Ordinal);
        Fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', identities))));
        ContractAbiHash = ContractAbi.Fingerprint(paths);
    }

    public IReadOnlyList<MetadataReference> References { get; }
#endif

    public string Fingerprint { get; }

    public string ContractAbiHash { get; }

    public static ReferenceSet FromDefaultContext() => Default.Value;

    private static ReferenceSet Build()
    {
#if DIGITALBRAIN_AOT
        return new ReferenceSet();
#else
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
        {
            return new ReferenceSet([]);
        }

        var available = CollectAvailableAssemblies();
        var carried = CloseOverDependencies(available);
        return new ReferenceSet([.. carried.Order(StringComparer.OrdinalIgnoreCase).Select(name => (MetadataReference)MetadataReference.CreateFromFile(available[name]))]);
#endif
    }

#if !DIGITALBRAIN_AOT
    private static Dictionary<string, string> CollectAvailableAssemblies()
    {
        var available = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in AssemblyLoadContext.Default.Assemblies)
        {
            if (TryGetLocation(assembly) is { } entry)
            {
                _ = available.TryAdd(entry.Name, entry.Location);
            }
        }

        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(File.Exists);
        foreach (var path in trusted)
        {
            _ = available.TryAdd(Path.GetFileNameWithoutExtension(path), path);
        }

        return available;
    }

    private static (string Name, string Location)? TryGetLocation(Assembly assembly)
    {
        if (assembly.IsDynamic)
        {
            return null;
        }

        string location;
        try
        {
            location = assembly.Location;
        }
        catch (NotSupportedException)
        {
            return null;
        }

        return location.Length > 0 && assembly.GetName().Name is { } name ? (name, location) : null;
    }

    private static HashSet<string> CloseOverDependencies(Dictionary<string, string> available)
    {
        var carried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(available.Keys);
        while (pending.TryPop(out var name))
        {
            if (!visited.Add(name) || ReadDependencies(available[name]) is not { } dependencies)
            {
                continue;
            }

            _ = carried.Add(name);
            foreach (var dependency in dependencies)
            {
                if (available.ContainsKey(dependency) && !visited.Contains(dependency))
                {
                    pending.Push(dependency);
                }
            }
        }

        return carried;
    }

    private static List<string>? ReadDependencies(string path)
    {
        try
        {
            using var image = new PEReader(File.OpenRead(path));
            if (!image.HasMetadata)
            {
                return null;
            }

            var metadata = image.GetMetadataReader();
            if (!metadata.IsAssembly)
            {
                return null;
            }

            return [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))];
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }
#endif
}
