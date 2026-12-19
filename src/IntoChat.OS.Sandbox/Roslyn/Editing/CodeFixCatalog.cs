using System.Reflection;
using Microsoft.CodeAnalysis.CodeFixes;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed class CodeFixCatalog
{
    private readonly Lazy<IReadOnlyList<CodeFixProvider>> _providers = new(Discover);

    public IReadOnlyList<CodeFixProvider> Providers => _providers.Value;

    public IEnumerable<CodeFixProvider> For(string diagnosticId)
        => Providers.Where(provider => provider.FixableDiagnosticIds.Contains(diagnosticId, StringComparer.Ordinal));

    private static IReadOnlyList<CodeFixProvider> Discover()
    {
        var assembly = Assembly.Load("Microsoft.CodeAnalysis.CSharp.Features");
        var types = LoadTypes(assembly);
        var providers = new List<CodeFixProvider>();
        foreach (var type in types)
        {
            if (TryCreateProvider(type) is { } provider)
            {
                providers.Add(provider);
            }
        }

        return providers;
    }

    private static Type?[] LoadTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException partial)
        {
            return partial.Types;
        }
    }

    private static CodeFixProvider? TryCreateProvider(Type? type)
    {
        if (type is null || type.IsAbstract || !typeof(CodeFixProvider).IsAssignableFrom(type)
            || type.GetCustomAttribute<ExportCodeFixProviderAttribute>() is null)
        {
            return null;
        }

        var constructor = type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes);
        if (constructor is null)
        {
            return null;
        }

        try
        {
            return (CodeFixProvider)constructor.Invoke(null);
        }
        catch (TargetInvocationException)
        {
            return null;
        }
    }
}
