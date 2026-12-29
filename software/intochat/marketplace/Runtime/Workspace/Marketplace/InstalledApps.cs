using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class InstalledApps
{
    public static Task<IReadOnlyList<(string Name, AppSnapshot Snapshot)>> Read(INeuronProxies brain, IBrainObserver kernel, string scope, CancellationToken ct)
        => Read(brain, kernel, scope, ct, skipNames: null);

    public static async Task<IReadOnlyList<(string Name, AppSnapshot Snapshot)>> Read(
        INeuronProxies brain, IBrainObserver kernel, string scope, CancellationToken ct, IReadOnlySet<string>? skipNames)
    {
        var brainId = new BrainId(scope);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = await CollectAppNamesAsync(kernel, brainId, seen, skipNames, ct).ConfigureAwait(true);
        if (names.Count == 0) { return []; }
        return await Task.WhenAll(names.Select(async n => (n, await brain.Get<IApp>(IntoChat.Sdk.Sandbox.Primitives.AppRef.Of(brainId, n).Key).Read().WaitAsync(ct).ConfigureAwait(true)))).ConfigureAwait(true);
    }

    public static bool UpdateAvailable(AppSnapshot snapshot, IReadOnlyList<MarketplaceListing> listings)
        => CatalogEntry.IsUpdateAvailable(snapshot, listings);

    private static async Task<List<string>> CollectAppNamesAsync(
        IBrainObserver kernel, BrainId brainId, HashSet<string> seen, IReadOnlySet<string>? skipNames, CancellationToken ct)
    {
        List<string> names = [];
        await foreach (var instance in kernel.Instances<IApp>(ct).ConfigureAwait(true))
        {
            if (!IntoChat.Sdk.Sandbox.Primitives.AppRef.TryParse(brainId, instance.Key, out var app)
                && (!NeuronId.TryParse(instance.Key, out var parsed) || !IntoChat.Sdk.Sandbox.Primitives.AppRef.TryParse(brainId, parsed.FullKey(), out app)))
            { continue; }
            if ((skipNames is null || !skipNames.Contains(app.Name)) && seen.Add(app.Name)) { names.Add(app.Name); }
        }
        names.Sort(StringComparer.Ordinal);
        return names;
    }
}
