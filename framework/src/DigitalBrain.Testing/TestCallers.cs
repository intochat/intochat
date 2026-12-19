using DigitalBrain.Access;

namespace DigitalBrain.Testing;

public static class TestCallers
{
    public static Caller Hop(Caller caller, NeuronId? from, Type? fromClass, bool inside = true)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return caller.Hop(via: from, inside: inside, from: from, fromClass: fromClass);
    }

    public static Caller Stand(Caller caller, Standing standing, bool presentEdgeApp = false)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return EdgeAuthority.CreateInternal().Stand(caller, standing, presentEdgeApp);
    }

    public static Caller With(Caller caller, Standing standing, Agency agency)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(agency);
        return caller.WithAuthority(standing, agency);
    }
}
