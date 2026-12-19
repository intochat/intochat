using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Limits;
using DigitalBrain.Modules;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal static class ModuleTypeScoping
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Neuron and module classes are preserved at compile time by AotPreservationGenerator.")]
    internal static IEnumerable<Type> Loadable(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error) { return error.Types.OfType<Type>(); }
    }

    internal static IEnumerable<Type> SelectedLoadable(IEnumerable<Assembly> assemblies, IEnumerable<Type> selectedModules)
    {
        var selectedByAssembly = selectedModules.Distinct().GroupBy(static m => m.Assembly).ToDictionary(static g => g.Key, static g => g.ToHashSet());
        foreach (var assembly in assemblies)
        {
            var types = Loadable(assembly).ToArray();
            foreach (var filtered in FilterAssemblyTypes(types, selectedByAssembly.GetValueOrDefault(assembly)))
            {
                yield return filtered;
            }
        }
    }

    private static IEnumerable<Type> FilterAssemblyTypes(Type[] types, HashSet<Type>? selectedInAssembly)
    {
        if (selectedInAssembly is null) { return types; }
        var declaredModules = types.Where(IsModuleClass).ToArray();
        if (!HasDisjointNamespaces(declaredModules)) { return types; }
        return types.Where(t => { var owners = OwningModules(t, declaredModules); return owners.Count == 0 || owners.Any(selectedInAssembly.Contains); });
    }

    private static bool IsModuleClass(Type t)
        => t is { IsClass: true, IsAbstract: false } && typeof(DigitalBrain.Modules.Module).IsAssignableFrom(t) && t.IsDefined(typeof(ModuleAttribute), inherit: false);

    private static bool HasDisjointNamespaces(Type[] declaredModules)
    {
        var namespaces = declaredModules.Select(static m => m.Namespace).Where(static ns => !string.IsNullOrEmpty(ns)).Distinct(StringComparer.Ordinal).ToArray();
        if (namespaces.Length <= 1) { return false; }
        for (var i = 0; i < namespaces.Length; i++)
        {
            for (var j = 0; j < namespaces.Length; j++)
            {
                if (i != j && namespaces[j]!.Length > namespaces[i]!.Length && namespaces[j]![namespaces[i]!.Length] == '.' && namespaces[j]!.StartsWith(namespaces[i]!, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static List<Type> OwningModules(Type type, Type[] declaredModules)
    {
        if (declaredModules.Length <= 1 || string.IsNullOrEmpty(type.Namespace)) { return []; }
        var ns = type.Namespace;
        var bestLength = -1;
        var best = new List<Type>();
        foreach (var module in declaredModules)
        {
            var modNs = module.Namespace;
            if (string.IsNullOrEmpty(modNs)) { continue; }
            var matches = string.Equals(ns, modNs, StringComparison.Ordinal) || (ns.Length > modNs.Length && ns[modNs.Length] == '.' && ns.StartsWith(modNs, StringComparison.Ordinal));
            if (!matches) { continue; }
            if (modNs.Length > bestLength) { bestLength = modNs.Length; best.Clear(); best.Add(module); }
            else if (modNs.Length == bestLength) { best.Add(module); }
        }
        return best;
    }

    internal static IReadOnlyList<ActionDescriptor> ScanActions(IEnumerable<Assembly> assemblies, IEnumerable<Type> selectedModules)
    {
        var selectedByAssembly = selectedModules.Distinct().GroupBy(static m => m.Assembly).ToDictionary(static g => g.Key, static g => g.ToHashSet());
        var actions = new Dictionary<string, ActionDescriptor>(StringComparer.Ordinal);
        foreach (var assembly in assemblies)
        {
            var hasSelection = selectedByAssembly.TryGetValue(assembly, out var selectedInAssembly);
            foreach (var type in Loadable(assembly).Where(IsModuleClass))
            {
                if (!hasSelection || selectedInAssembly!.Contains(type)) { CollectModuleActions(type, actions); }
            }
        }
        return [.. actions.Values];
    }

    private static void CollectModuleActions(Type type, Dictionary<string, ActionDescriptor> actions)
    {
        try
        {
            foreach (var action in ModuleManifest.Of(type).Actions) { _ = actions.TryAdd(action.Name, action); }
        }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException) { _ = error; }
    }
}
