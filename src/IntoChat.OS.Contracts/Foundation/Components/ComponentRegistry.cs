using System.Collections.Concurrent;

namespace DigitalBrain.Components;

public static class ComponentRegistry
{
    private static readonly ConcurrentDictionary<Type, ComponentId> Registrations = new();

    public static void Register(Type neuronClass, ComponentId component)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        ArgumentException.ThrowIfNullOrWhiteSpace(component.Value, nameof(component));
        Registrations[neuronClass] = component;
    }

    public static ComponentId? Of(Type neuronClass)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        return Registrations.TryGetValue(neuronClass, out var component) ? component : null;
    }
}
