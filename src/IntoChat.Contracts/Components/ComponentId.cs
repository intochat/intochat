using System.Collections.Concurrent;

namespace IntoChat.Components;

public readonly record struct ComponentId(string Value)
{
    public override string ToString() => Value ?? string.Empty;
}

public static class ComponentOwnerRegistry
{
    private static readonly ConcurrentDictionary<Type, ComponentId> ByType = new();

    public static void Register(Type neuronClass, ComponentId componentId)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        ByType[neuronClass] = componentId;
    }

    public static ComponentId? Resolve(Type? neuronClass)
    {
        if (neuronClass is null) { return null; }
        if (ByType.TryGetValue(neuronClass, out var explicitId)) { return explicitId; }
        var attr = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<IntoChat.Neurons.NeuronAttribute>(neuronClass, inherit: false);
        return attr?.Type is { Length: > 0 } t && t.StartsWith("app.", StringComparison.Ordinal) ? new ComponentId(t) : null;
    }
}
