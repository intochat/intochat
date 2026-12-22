namespace IntoChat.OS.Host.Custody.PinVault;

public static class PinVaultZeroizationRegistry
{
    private sealed class Bucket
    {
        public readonly Lock Gate = new();
        public readonly List<WeakReference<IPinnedSecretStore>> Active = [];
    }

    private static readonly Bucket Global = new();
    private static readonly AsyncLocal<Bucket?> ScopedBucket = new();

    public static IDisposable EnterIsolatedTestScope()
    {
        var previous = ScopedBucket.Value;
        ScopedBucket.Value = new Bucket();
        return new ScopeRestore(previous);
    }

    public static void Register(IPinnedSecretStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var bucket = ScopedBucket.Value ?? Global;
        lock (bucket.Gate)
        {
            PruneLocked(bucket.Active);
            bucket.Active.Add(new WeakReference<IPinnedSecretStore>(store));
        }
    }

    public static void ZeroizeAllActive()
    {
        var bucket = ScopedBucket.Value ?? Global;
        foreach (var store in CaptureSnapshot(bucket))
        {
            store.ZeroizeAll();
        }
    }

    private static List<IPinnedSecretStore> CaptureSnapshot(Bucket bucket)
    {
        lock (bucket.Gate)
        {
            var snapshot = new List<IPinnedSecretStore>(bucket.Active.Count);
            for (var i = bucket.Active.Count - 1; i >= 0; i--)
            {
                if (bucket.Active[i].TryGetTarget(out var store))
                {
                    snapshot.Add(store);
                }
                else
                {
                    bucket.Active.RemoveAt(i);
                }
            }

            return snapshot;
        }
    }

    private static void PruneLocked(List<WeakReference<IPinnedSecretStore>> active)
    {
        for (var i = active.Count - 1; i >= 0; i--)
        {
            if (!active[i].TryGetTarget(out _))
            {
                active.RemoveAt(i);
            }
        }
    }

    private sealed class ScopeRestore(Bucket? previous) : IDisposable
    {
        public void Dispose() => ScopedBucket.Value = previous;
    }
}
