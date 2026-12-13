using System.Reflection;
using System.Runtime.CompilerServices;

namespace DigitalBrain.Access;

/// <summary>
/// How the human behind a call is acting: in person, through a declared owner surface, through a delegate, through an app,
/// or not at all (the platform). Minted at the edge and only ever downgraded by the kernel on each hop (<see cref="Caller"/>).
/// </summary>
public abstract record Agency
{
    private Agency() { }

    /// <summary>The person, in person: not through a neuron, an app or an agent.</summary>
    public sealed record Direct : Agency;

    /// <summary>The person through a declared owner surface (<see cref="OwnerSurfaceAttribute"/>), or an edge app the edge proved them present on.</summary>
    public sealed record OwnerSurface(string Surface) : Agency;

    /// <summary>
    /// Someone or something acting for the person: an agent, a flow, or any neuron that is not an owner surface.
    /// <paramref name="Acts"/> is non-empty only for a declared <see cref="OwnerDelegateAttribute"/> minted by the edge.
    /// </summary>
    public sealed record Delegated(string Delegate, bool OwnerPresentOrigin, IReadOnlyList<string> Acts) : Agency
    {
        /// <summary>A delegate that declares no owner acts.</summary>
        public static Delegated Undeclared(string @delegate, bool ownerPresentOrigin = false) => new(@delegate, ownerPresentOrigin, []);

        /// <inheritdoc />
        public bool Equals(Delegated? other)
            => other is not null && string.Equals(Delegate, other.Delegate, StringComparison.Ordinal)
                && OwnerPresentOrigin == other.OwnerPresentOrigin && Acts.SequenceEqual(other.Acts, StringComparer.Ordinal);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Delegate, OwnerPresentOrigin, Acts.Count);
    }

    /// <summary>An app acting for the person, held to its grants.</summary>
    public sealed record App(string Key) : Agency;

    /// <summary>The kernel, the scheduler or a module: nobody's agency.</summary>
    public sealed record Platform : Agency;

    /// <summary>The agency an actor gets when nothing stronger was proven: what the actor kind and position alone allow.</summary>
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

    /// <summary>
    /// The agency after a hop through <paramref name="via"/>, a neuron of class <paramref name="viaClass"/>: a declared owner surface
    /// of the caller's own brain keeps a present person present, any other neuron makes them delegated. App, delegated and
    /// platform agency never rise.
    /// </summary>
    internal static Agency Hop(Agency current, BrainId brain, NeuronId? via, Type? viaClass, bool ownerPresent)
    {
        if (via is not { } neuron || current is not (Direct or OwnerSurface)) { return current; }
        var surface = neuron.Brain == brain && viaClass is not null && IsOwnerSurface(viaClass);
        return surface ? new OwnerSurface(neuron.Type) : Delegated.Undeclared(neuron.Type, ownerPresent);
    }

    // Weak: a neuron class from a collectible load context must stay unloadable.
    private static readonly ConditionalWeakTable<Type, StrongBox<bool>> Surfaces = new();

    /// <summary>Whether <paramref name="neuronClass"/> or one of its contracts declares <see cref="OwnerSurfaceAttribute"/>.</summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron classes and contract interfaces are preserved at compile time by AotPreservationGenerator.")]
    public static bool IsOwnerSurface(Type neuronClass)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        // A class from a collectible load context (a synapse unit, runtime-authored code) is never an owner surface, whatever it declares.
        return Surfaces.GetValue(neuronClass, static type => new(
            !type.Assembly.IsCollectible
            && type.GetCustomAttribute<OwnerSurfaceAttribute>(inherit: true) is not null
            || (!type.Assembly.IsCollectible && type.GetInterfaces().Any(static i => !i.Assembly.IsCollectible && i.GetCustomAttribute<OwnerSurfaceAttribute>() is not null)))).Value;
    }
}

/// <summary>
/// Declares a screen neuron through which the brain's owner acts in person. Only a person's own call through it keeps
/// <see cref="Agency.OwnerSurface"/>; an agent or app through it stays what it was.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, Inherited = true, AllowMultiple = false)]
public sealed class OwnerSurfaceAttribute : Attribute;

/// <summary>
/// Declares a flow or executor that acts for the brain's owner while the owner is away, and the owner acts it may do then.
/// Only <see cref="EdgeAuthority.OnBehalfOf(Actor.Person, BrainId, Type, NeuronId?, string?)"/> reads it. Step 1a (shadow mode):
/// the acts are inert. That mint starts at no standing and no owner-present origin, so <see cref="Caller.IsOwnerAct"/> never
/// admits a delegate yet; how a delegate run records its owner-present start and proves its standing is defined before the
/// owner checks switch to the predicate.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class OwnerDelegateAttribute(string name) : Attribute
{
    /// <summary>The delegate's name, as it appears in <see cref="Agency.Delegated.Delegate"/>.</summary>
    public string Name { get; } = name;

    /// <summary>The owner acts this delegate may do; empty means none.</summary>
    public string[] Acts { get; init; } = [];
}
