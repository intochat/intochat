using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace IntoChat.Contracts;

public readonly record struct PreservedType(
    [DynamicallyAccessedMembers(AssemblyTypeRegistry.PreservedMembers)]
    [property: DynamicallyAccessedMembers(AssemblyTypeRegistry.PreservedMembers)] Type Type);

public static class AssemblyTypeRegistry
{
    internal const DynamicallyAccessedMemberTypes PreservedMembers =
        DynamicallyAccessedMemberTypes.PublicMethods
        | DynamicallyAccessedMemberTypes.NonPublicMethods
        | DynamicallyAccessedMemberTypes.PublicProperties
        | DynamicallyAccessedMemberTypes.PublicFields
        | DynamicallyAccessedMemberTypes.Interfaces;

    private static readonly ConcurrentDictionary<Assembly, PreservedType[]> ByAssembly = new();
    private static readonly ConcurrentDictionary<Type, PreservedType> ByType = new();
    private static readonly ConcurrentDictionary<string, PreservedType> ByFullName = new(StringComparer.Ordinal);

    public static PreservedType Preserve<[DynamicallyAccessedMembers(PreservedMembers)] T>()
        => new(typeof(T));

    public static void Register(Assembly assembly, PreservedType[] types)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(types);
        ByAssembly[assembly] = types;
        foreach (var entry in types)
        {
            ByType[entry.Type] = entry;
            if (!string.IsNullOrWhiteSpace(entry.Type.FullName))
            {
                ByFullName[entry.Type.FullName] = entry;
            }
        }
    }

    public static ReadOnlySpan<PreservedType> GetTypes(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (!ByAssembly.TryGetValue(assembly, out var types))
        {
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            _ = ByAssembly.TryGetValue(assembly, out types);
        }

        return types ?? [];
    }

    public static bool TryGetPreserved(Type type, out PreservedType preserved)
    {
        ArgumentNullException.ThrowIfNull(type);
        return ByType.TryGetValue(type, out preserved);
    }

    public static bool TryFindByFullName(string fullName, out PreservedType preserved)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            preserved = default;
            return false;
        }

        return ByFullName.TryGetValue(fullName, out preserved);
    }

    public static IEnumerable<Assembly> RegisteredAssemblies => ByAssembly.Keys;
}
