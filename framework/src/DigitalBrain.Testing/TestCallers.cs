using DigitalBrain.Access;

namespace DigitalBrain.Testing;

/// <summary>
/// Callers as the kernel stamps them after a hop, for facts about owner checks that read <see cref="Caller.Standing"/> and
/// <see cref="Caller.Agency"/>. The edge mints a caller (<see cref="EdgeAuthority"/>); only the kernel hops it, so a fact uses these.
/// </summary>
public static class TestCallers
{
    /// <summary>
    /// <paramref name="caller"/> after neuron <paramref name="from"/>, of class <paramref name="fromClass"/> (null when this process did
    /// not load it), sent the call on; <paramref name="inside"/> is what the kernel stamps for the sender. A null
    /// <paramref name="from"/> is a hop no neuron sent, which keeps the agency.
    /// </summary>
    public static Caller Hop(Caller caller, NeuronId? from, Type? fromClass, bool inside = true)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.Hop(via: from, inside: inside, from: from, fromClass: fromClass);
    }

    /// <summary>
    /// <paramref name="caller"/> as the edge stands it once its membership decision proved <paramref name="standing"/>
    /// (<c>BrainRouteGroups.Stood</c>); <paramref name="presentEdgeApp"/> as the edge passes it for the shipped cli.
    /// </summary>
    public static Caller Stand(Caller caller, Standing standing, bool presentEdgeApp = false)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return EdgeAuthority.CreateInternal().Stand(caller, standing, presentEdgeApp);
    }

    /// <summary><paramref name="caller"/> carrying <paramref name="standing"/> and <paramref name="agency"/> as if the cluster had carried them.</summary>
    public static Caller With(Caller caller, Standing standing, Agency agency)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(agency);
        return caller.WithAuthority(standing, agency);
    }
}
