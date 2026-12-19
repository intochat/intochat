using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.UI;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.Runtime;

namespace IntoChat.OS.Modules.Apps;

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
        var dynamicIds = await CollectDynamicIdsAsync(kernel, brainId, seen, skipNames, ct).ConfigureAwait(true);
        if (names.Count == 0 && dynamicIds.Count == 0) { return []; }
        var results = new List<(string Name, AppSnapshot Snapshot)>(names.Count + dynamicIds.Count);
        if (names.Count > 0)
        {
            results.AddRange(await Task.WhenAll(names.Select(async n => (n, await brain.Get<IApp>(Host.Primitives.AppRef.Of(brainId, n).Key).Read().WaitAsync(ct).ConfigureAwait(true)))).ConfigureAwait(true));
        }
        if (dynamicIds.Count > 0)
        {
            var reads = await Task.WhenAll(dynamicIds.Select(id => TryReadDynamicAsync(brain, brainId, id, ct))).ConfigureAwait(true);
            foreach (var entry in reads) { if (entry is { } dyn) { results.Add(dyn); } }
        }
        return results;
    }

    public static bool UpdateAvailable(AppSnapshot snapshot, IReadOnlyList<MarketplaceListing> listings)
        => CatalogEntry.IsUpdateAvailable(snapshot, listings);

    private static async Task<List<string>> CollectAppNamesAsync(
        IBrainObserver kernel, BrainId brainId, HashSet<string> seen, IReadOnlySet<string>? skipNames, CancellationToken ct)
    {
        List<string> names = [];
        await foreach (var instance in kernel.Instances<IApp>(ct).ConfigureAwait(true))
        {
            if (!Host.Primitives.AppRef.TryParse(brainId, instance.Key, out var app)
                && (!NeuronId.TryParse(instance.Key, out var parsed) || !Host.Primitives.AppRef.TryParse(brainId, parsed.FullKey(), out app)))
            { continue; }
            if ((skipNames is null || !skipNames.Contains(app.Name)) && seen.Add(app.Name)) { names.Add(app.Name); }
        }
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    private static async Task<List<string>> CollectDynamicIdsAsync(
        IBrainObserver kernel, BrainId brainId, HashSet<string> seen, IReadOnlySet<string>? skipNames, CancellationToken ct)
    {
        List<string> ids = [];
        await foreach (var instance in kernel.Instances<IDynamicScreen>(ct).ConfigureAwait(true))
        {
            if (!string.IsNullOrWhiteSpace(instance.Type) && !string.Equals(instance.Type, IDynamicScreen.TypeName, StringComparison.Ordinal)) { continue; }
            var id = TryExtractDynamicScreenId(brainId, instance.Key);
            if (!string.IsNullOrWhiteSpace(id) && (skipNames is null || !skipNames.Contains(id)) && seen.Add(id)) { ids.Add(id); }
        }
        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    private static async Task<(string Name, AppSnapshot Snapshot)?> TryReadDynamicAsync(INeuronProxies brain, BrainId brainId, string screenId, CancellationToken ct)
    {
        try
        {
            var spec = await brain.Get<IDynamicScreen>(new NeuronId(brainId, IDynamicScreen.TypeName, screenId)).ReadSpec().WaitAsync(ct).ConfigureAwait(true);
            if (spec is null || string.IsNullOrWhiteSpace(spec.Title)) { return null; }
            var manifest = new AppManifest(spec.Title, "Dynamic VibeOS app", [], [], [], Icon: "sparkles", Category: "Workspace", Launch: AppLaunch.Windowed);
            return (screenId, new AppSnapshot(screenId, manifest, string.Empty, new(), new(), new(), "1.0.0", AppStatus.Live, [], []));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
    }

    private static string? TryExtractDynamicScreenId(BrainId brainId, string instanceKey)
    {
        if (string.IsNullOrWhiteSpace(instanceKey)) { return null; }
        if (NeuronId.TryParse(instanceKey, out var parsed) && parsed.Brain == brainId && string.Equals(parsed.Type, IDynamicScreen.TypeName, StringComparison.Ordinal))
        { return parsed.Key; }
        var prefix = brainId.Value + "/";
        if (!instanceKey.StartsWith(prefix, StringComparison.Ordinal)) { return null; }
        var rest = instanceKey[prefix.Length..];
        return rest.Contains('/', StringComparison.Ordinal) ? null : rest;
    }
}
