using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DigitalBrain.Invocation;

internal sealed class CollectibleTypeInfoResolver(IJsonTypeInfoResolver inner) : IJsonTypeInfoResolver
{
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Used only for collectible AssemblyLoadContexts on JIT runtimes.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Used only for collectible AssemblyLoadContexts on JIT runtimes.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Used only for collectible AssemblyLoadContexts on JIT runtimes.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Used only for collectible AssemblyLoadContexts on JIT runtimes.")]
    public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(options);
        if (!type.IsCollectible) { return inner.GetTypeInfo(type, options); }
        var info = JsonTypeInfo.CreateJsonTypeInfo(type, options);
        if (!type.IsAbstract && !type.IsInterface && !type.IsValueType && type.GetConstructor(Type.EmptyTypes) is { } constructor)
        {
            info.CreateObject = () => constructor.Invoke(null);
        }
        if (info.Kind != JsonTypeInfoKind.Object) { return info; }
        if (info.CreateObject is null && !type.IsAbstract && !type.IsInterface) { info.CreateObject = () => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type); }
        AddReflectedProperties(type, info, options);
        return info;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Used only for collectible AssemblyLoadContexts on JIT runtimes.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Used only for collectible AssemblyLoadContexts on JIT runtimes.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Used only for collectible AssemblyLoadContexts on JIT runtimes.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Used only for collectible AssemblyLoadContexts on JIT runtimes.")]
    private static void AddReflectedProperties(Type type, JsonTypeInfo info, JsonSerializerOptions options)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.GetMethod is not { IsPublic: true } || property.IsDefined(typeof(JsonIgnoreAttribute), true)) { continue; }
            var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? options.PropertyNamingPolicy?.ConvertName(property.Name) ?? property.Name;
            var json = info.CreateJsonPropertyInfo(property.PropertyType, name);
            var reflected = property;
            json.Get = target => reflected.GetValue(target);
            if (property.SetMethod is not null) { json.Set = (target, value) => reflected.SetValue(target, value); }
            info.Properties.Add(json);
        }
    }
}
