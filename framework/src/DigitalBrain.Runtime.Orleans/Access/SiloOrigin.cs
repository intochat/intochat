using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Access;

public static class SiloOrigin
{
    private const string Key = "db.internal.silo_origin";
    private static readonly object Token = new();

    public static bool IsCurrent => ReferenceEquals(RequestContext.Get(Key), Token);

    internal static void Stamp() => RequestContext.Set(Key, Token);

    public static IDisposable Enter()
    {
        var prior = RequestContext.Get(Key);
        Stamp();
        return new Restore(prior);
    }

    private sealed class Restore(object? prior) : IDisposable
    {
        public void Dispose()
        {
            if (prior is null) { RequestContext.Remove(Key); }
            else { RequestContext.Set(Key, prior); }
        }
    }
}
