using System.Reflection;
using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Sdk.Identity.Access;

public abstract record Agency
{
    private Agency() { }

    public sealed record Direct : Agency;

    public sealed record OwnerSurface(string Surface) : Agency;

    public sealed record Delegated(string Delegate, bool OwnerPresentOrigin = false) : Agency;

    public sealed record App(string Key) : Agency;

    public sealed record Platform : Agency;

    public static Agency Of(Actor actor, NeuronId? via, bool inside)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return actor switch
        {
            Actor.Person when via is null && !inside => new Direct(),
            Actor.Person => new Delegated(via?.Type ?? "inside"),
            Actor.Agent => new Delegated("agent"),
            Actor.App app => new App(app.Key),
            _ => new Platform(),
        };
    }

    internal static Agency Hop(Agency current, BrainId brain, NeuronId? via, Type? viaClass, bool ownerPresent)
    {
        if (via is not { } neuron || current is not (Direct or OwnerSurface)) { return current; }
        var surface = neuron.Brain == brain && viaClass is not null && IsOwnerSurface(viaClass);
        return surface ? new OwnerSurface(neuron.Type) : new Delegated(neuron.Type, ownerPresent);
    }

    private static readonly ConditionalWeakTable<Type, StrongBox<bool>> Surfaces = new();

    public static bool IsOwnerSurface(Type neuronClass)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        return Surfaces.GetValue(neuronClass, static type =>
        {
            if (type.Assembly.IsCollectible) { return new(false); }
            if (type.GetCustomAttribute<OwnerSurfaceAttribute>(inherit: true) is not null) { return new(true); }
            if (IntoChat.Contracts.AssemblyTypeRegistry.TryGetPreserved(type, out var preserved))
            {
                return new(preserved.Type.GetInterfaces().Any(static i => !i.Assembly.IsCollectible && i.GetCustomAttribute<OwnerSurfaceAttribute>() is not null));
            }

            return new(false);
        }).Value;
    }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, Inherited = true, AllowMultiple = false)]
public sealed class OwnerSurfaceAttribute : Attribute;
