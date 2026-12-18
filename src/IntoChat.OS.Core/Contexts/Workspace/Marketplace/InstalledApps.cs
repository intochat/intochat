using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.Runtime;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Modules.Apps;

// The apps a brain holds, by name, and whether a listed copy has a newer version: what GET /apps
// shows and what the app store groups.
internal static class InstalledApps
{
    public static Task<IReadOnlyList<(string Name, AppSnapshot Snapshot)>> Read(INeuronProxies brain, IBrainObserver kernel, string scope, CancellationToken ct)
        => Read(brain, kernel, scope, ct, skipNames: null);

    public static async Task<IReadOnlyList<(string Name, AppSnapshot Snapshot)>> Read(
        INeuronProxies brain,
        IBrainObserver kernel,
        string scope,
        CancellationToken ct,
        IReadOnlySet<string>? skipNames)
    {
        var brainId = new BrainId(scope);
        List<string> names = [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (var instance in kernel.Instances<IApp>(ct))
        {
            if (!IntoChat.OS.Host.Primitives.AppRef.TryParse(brainId, instance.Key, out var app)
                && (!NeuronId.TryParse(instance.Key, out var parsedId)
                    || !IntoChat.OS.Host.Primitives.AppRef.TryParse(brainId, parsedId.FullKey(), out app)))
            {
                continue;
            }

            if ((skipNames is null || !skipNames.Contains(app.Name)) && seen.Add(app.Name))
            {
                names.Add(app.Name);
            }
        }
        names.Sort(StringComparer.Ordinal);

        List<string> dynamicIds = [];
        await foreach (var instance in kernel.Instances<IDynamicScreen>(ct))
        {
            if (!string.IsNullOrWhiteSpace(instance.Type)
                && !string.Equals(instance.Type, IDynamicScreen.TypeName, StringComparison.Ordinal))
            {
                continue;
            }

            var screenId = TryExtractDynamicScreenId(brainId, instance.Key);
            if (string.IsNullOrWhiteSpace(screenId))
            {
                continue;
            }

            if ((skipNames is null || !skipNames.Contains(screenId)) && seen.Add(screenId))
            {
                dynamicIds.Add(screenId);
            }
        }
        dynamicIds.Sort(StringComparer.Ordinal);

        if (names.Count == 0 && dynamicIds.Count == 0)
        {
            return [];
        }

        var results = new List<(string Name, AppSnapshot Snapshot)>(names.Count + dynamicIds.Count);
        if (names.Count > 0)
        {
            var reads = names.Select(async name =>
                (name, await brain.Get<IApp>(IntoChat.OS.Host.Primitives.AppRef.Of(brainId, name).Key).Read().WaitAsync(ct)));
            results.AddRange(await Task.WhenAll(reads));
        }

        if (dynamicIds.Count > 0)
        {
            var dynamicReads = dynamicIds.Select(async screenId =>
            {
                try
                {
                    var spec = await brain.Get<IDynamicScreen>(new NeuronId(brainId, IDynamicScreen.TypeName, screenId)).ReadSpec().WaitAsync(ct);
                    if (spec is null || string.IsNullOrWhiteSpace(spec.Title))
                    {
                        return ((string Name, AppSnapshot Snapshot)?)null;
                    }

                    var snapshot = new AppSnapshot(
                        Name: screenId,
                        Manifest: new AppManifest(
                            Title: spec.Title,
                            Description: "Dynamic VibeOS app",
                            Operations: [],
                            Settings: [],
                            Slots: [],
                            Icon: "sparkles",
                            Category: "Workspace",
                            Launch: AppLaunch.Windowed),
                        Spec: string.Empty,
                        Files: new Dictionary<string, string>(),
                        Settings: new Dictionary<string, string>(),
                        Connections: new Dictionary<string, string>(),
                        Version: "1.0.0",
                        Status: AppStatus.Live,
                        Activity: [],
                        Versions: []);
                    return (screenId, snapshot);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return null;
                }
            });

            foreach (var entry in await Task.WhenAll(dynamicReads))
            {
                if (entry is { } dynamicApp)
                {
                    results.Add(dynamicApp);
                }
            }
        }

        return results;
    }

    private static string? TryExtractDynamicScreenId(BrainId brainId, string instanceKey)
    {
        if (string.IsNullOrWhiteSpace(instanceKey))
        {
            return null;
        }

        if (NeuronId.TryParse(instanceKey, out var parsed)
            && parsed.Brain == brainId
            && string.Equals(parsed.Type, IDynamicScreen.TypeName, StringComparison.Ordinal))
        {
            return parsed.Key;
        }

        var prefix = brainId.Value + "/";
        if (instanceKey.StartsWith(prefix, StringComparison.Ordinal))
        {
            var rest = instanceKey[prefix.Length..];
            if (!rest.Contains('/', StringComparison.Ordinal))
            {
                return rest;
            }
        }

        return null;
    }

    // The same rule as AppInstaller.Entry: an unedited copy whose publisher listed a newer version.
    public static bool UpdateAvailable(AppSnapshot snapshot, IReadOnlyList<MarketplaceListing> listings)
        => CatalogEntry.IsUpdateAvailable(snapshot, listings);
}
