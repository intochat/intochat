using System.Reflection;
using System.Runtime.CompilerServices;
using ArchUnitNET.Loader;
using Type = System.Type;

namespace IntoChat.Architecture.Tests.Unit;

internal static class ProductionArchitecture
{
    internal static readonly System.Reflection.Assembly[] Assemblies = File.ReadAllLines(
        Path.Combine(AppContext.BaseDirectory, "ArchitectureAssemblies.txt"))
        .Where(name => !string.IsNullOrWhiteSpace(name))
        .Select(static name => string.Equals(name, "IntoChat.Sandbox", StringComparison.Ordinal) ? "IntoChat.OS.Sandbox" : name)
        .Distinct()
        .Select(System.Reflection.Assembly.Load).ToArray();

    internal static readonly Type[] Types = Assemblies.SelectMany(GetLoadableTypes)
        .Where(IsProductionType).ToArray();

    private static bool IsProductionType(Type type)
    {
        try
        {
            return type.Namespace?.StartsWith("OrleansCodeGen", StringComparison.Ordinal) != true
                && !type.IsDefined(typeof(CompilerGeneratedAttribute), false)
                && !type.IsDefined(typeof(System.CodeDom.Compiler.GeneratedCodeAttribute), false);
        }
        catch (TypeLoadException)
        {
            return false;
        }
    }

    private static IEnumerable<Type> GetLoadableTypes(System.Reflection.Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    internal static readonly Lazy<ArchUnitNET.Domain.Architecture> Graph = new(() =>
        new ArchLoader().LoadAssemblies(Assemblies).Build());
}
