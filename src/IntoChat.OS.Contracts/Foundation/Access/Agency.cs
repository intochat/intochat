using System.Reflection;
using System.Runtime.CompilerServices;

namespace DigitalBrain.Access;

public abstract record Agency
{
    private Agency() { }

    public sealed record Direct : Agency;

    public sealed record OwnerSurface(string Surface) : Agency;

    public sealed record Delegated(string Delegate, bool OwnerPresentOrigin, IReadOnlyList<string> Acts) : Agency
    {
        public static Delegated Undeclared(string @delegate, bool ownerPresentOrigin = false) => new(@delegate, ownerPresentOrigin, []);

        public bool Equals(Delegated? other)
            => other is not null && string.Equals(Delegate, other.Delegate, StringComparison.Ordinal)
                && OwnerPresentOrigin == other.OwnerPresentOrigin && Acts.SequenceEqual(other.Acts, StringComparer.Ordinal);

        public override int GetHashCode() => HashCode.Combine(Delegate, OwnerPresentOrigin, Acts.Count);
    }

    public sealed record App(string Key) : Agency;

    public sealed record Platform : Agency;

    public static Agency Of(Actor actor, NeuronId? via, bool inside)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return actor switch
        {
            Actor.Person when via is null && !inside => new Direct(),
            Actor.Person => Delegated.Undeclared(via?.Type ?? "inside"),
            Actor.Agent => Delegated.Undeclared("agent"),
            Actor.App app => new App(app.Key),
            _ => new Platform(),
        };
    }

    internal static Agency Hop(Agency current, BrainId brain, NeuronId? via, Type? viaClass, bool ownerPresent)
    {
        if (via is not { } neuron || current is not (Direct or OwnerSurface)) { return current; }
        var surface = neuron.Brain == brain && viaClass is not null && IsOwnerSurface(viaClass);
        return surface ? new OwnerSurface(neuron.Type) : Delegated.Undeclared(neuron.Type, ownerPresent);
    }

    private static readonly ConditionalWeakTable<Type, StrongBox<bool>> Surfaces = new();

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron classes and contract interfaces are preserved at compile time by AotPreservationGenerator.")]
    public static bool IsOwnerSurface(Type neuronClass)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        return Surfaces.GetValue(neuronClass, static type => new(
            !type.Assembly.IsCollectible
            && type.GetCustomAttribute<OwnerSurfaceAttribute>(inherit: true) is not null
            || (!type.Assembly.IsCollectible && type.GetInterfaces().Any(static i => !i.Assembly.IsCollectible && i.GetCustomAttribute<OwnerSurfaceAttribute>() is not null)))).Value;
    }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, Inherited = true, AllowMultiple = false)]
public sealed class OwnerSurfaceAttribute : Attribute;

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class OwnerDelegateAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    public string[] Acts { get; init; } = [];
}
