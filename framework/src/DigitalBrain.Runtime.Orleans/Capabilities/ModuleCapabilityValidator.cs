using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Capabilities;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;

namespace DigitalBrain.Runtime.Orleans.Capabilities;

public static class ModuleCapabilityValidator
{
    public static void Validate(CapabilityRegistry registry, IEnumerable<Type> moduleTypes)
    {
        ArgumentNullException.ThrowIfNull(moduleTypes);
        Validate(registry, moduleTypes.Select(type =>
        {
            var manifest = ModuleManifest.Of(type);
            return new ModuleCandidate(manifest.Id ?? type.FullName ?? type.Name, manifest.Provides, NeuronTypes(type.Assembly), manifest.Requires);
        }));
    }

    internal static void Validate(CapabilityRegistry registry, IEnumerable<ModuleCandidate> modules)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(modules);
        var issues = new List<string>();
        var singleProviders = new Dictionary<CapabilityId, string>();
        foreach (var module in modules)
        {
            ValidateProvides(registry, module, singleProviders, issues);
            ValidateRequires(registry, module, issues);
        }
        if (issues.Count > 0) { throw new InvalidOperationException(string.Join(Environment.NewLine, issues)); }
    }

    private static void ValidateProvides(
        CapabilityRegistry registry, ModuleCandidate module, Dictionary<CapabilityId, string> singleProviders, List<string> issues)
    {
        foreach (var capability in module.Provides)
        {
            if (!registry.Known(capability)) { issues.Add($"Module '{module.Id}' provides unknown capability {capability}."); continue; }
            var bindings = registry.BindingsOf(capability);
            if (bindings.Count > 0 && !module.NeuronTypes.Any(neuron => bindings.Any(binding => binding.IsAssignableFrom(neuron))))
            {
                issues.Add($"Module '{module.Id}' provides {capability} but contains no neuron implementing {registry.ContractOf(capability)?.Name}.");
            }
            if (registry.IsSingle(capability))
            {
                if (singleProviders.TryGetValue(capability, out var first))
                {
                    issues.Add($"Modules '{first}' and '{module.Id}' both provide {capability}, a single-connection capability.");
                }
                else
                {
                    singleProviders[capability] = module.Id;
                }
            }
        }
    }

    private static void ValidateRequires(CapabilityRegistry registry, ModuleCandidate module, List<string> issues)
    {
        foreach (var required in module.Requires ?? [])
        {
            if (!registry.Known(required)) { issues.Add($"Module '{module.Id}' requires unknown capability {required}."); }
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Neuron classes are preserved at compile time by AotPreservationGenerator.")]
    private static Type[] NeuronTypes(Assembly assembly)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException partial) { types = [.. partial.Types.OfType<Type>()]; }
        return [.. types.Where(type => type.IsClass && !type.IsAbstract && type.IsDefined(typeof(NeuronAttribute), inherit: false))];
    }
}

internal sealed record ModuleCandidate(
    string Id,
    IReadOnlyList<CapabilityId> Provides,
    IReadOnlyList<Type> NeuronTypes,
    IReadOnlyList<CapabilityId>? Requires = null);
