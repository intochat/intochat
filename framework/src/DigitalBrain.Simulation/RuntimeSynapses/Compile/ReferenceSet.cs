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

/// <summary>The metadata references a synapse compiles against, with a fingerprint that feeds the build hash.</summary>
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
    /// <summary>Creates a set over the given file-backed references.</summary>
    /// <param name="references">The references; each must be a <see cref="PortableExecutableReference"/> with a file path.</param>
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

    /// <summary>The metadata references.</summary>
    public IReadOnlyList<MetadataReference> References { get; }
#endif

    /// <summary>SHA-256 hex over the sorted <c>name|version</c> of every reference.</summary>
    public string Fingerprint { get; }

    /// <summary>
    /// SHA-256 hex over the exported API surface of the referenced contract assemblies (simple name, exported types and
    /// members, signal/state/neuron aliases). Changes when a contract a synapse compiles against changes shape.
    /// </summary>
    public string ContractAbiHash { get; }

    /// <summary>
    /// The default-context set: every assembly loaded in <see cref="AssemblyLoadContext.Default"/> (the framework, its
    /// contracts, loaded capability contracts) plus the trusted platform assemblies, closed by PE assembly references.
    /// Built once per process.
    /// </summary>
    /// <returns>The shared default set.</returns>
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
        var available = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in AssemblyLoadContext.Default.Assemblies)
        {
            if (assembly.IsDynamic) { continue; }
            string location;
            try { location = assembly.Location; }
            catch (NotSupportedException) { continue; }
            if (location.Length > 0 && assembly.GetName().Name is { } name)
            {
                available.TryAdd(name, location);
            }
        }

        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(File.Exists);
        foreach (var path in trusted)
        {
            available.TryAdd(Path.GetFileNameWithoutExtension(path), path);
        }

        // Every candidate is a seed; the walk keeps only real assemblies and follows their references within the candidates.
        var carried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(available.Keys);
        while (pending.TryPop(out var name))
        {
            if (!visited.Add(name))
            {
                continue;
            }

            List<string> dependencies;
            try
            {
                using var image = new PEReader(File.OpenRead(available[name]));
                if (!image.HasMetadata)
                {
                    continue;
                }

                var metadata = image.GetMetadataReader();
                if (!metadata.IsAssembly)
                {
                    continue;
                }

                dependencies = [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))];
            }
            catch (BadImageFormatException)
            {
                // A non-PE file on the trusted list is not a reference.
                continue;
            }

            carried.Add(name);
            foreach (var dependency in dependencies)
            {
                if (available.ContainsKey(dependency) && !visited.Contains(dependency))
                {
                    pending.Push(dependency);
                }
            }
        }

        return new ReferenceSet([.. carried.Order(StringComparer.OrdinalIgnoreCase).Select(name => (MetadataReference)MetadataReference.CreateFromFile(available[name]))]);
#endif
    }
}
