using IntoChat.Host.Configuration;

namespace IntoChat.Modules.AI.Models;

internal static class RoleMaps
{
    internal static RoleMap Defaults => KnownModels.Defaults;

    internal static IEnumerable<ModelId> Deployment(RoleMap map, string? topology, ModelRole role)
    {
        ArgumentNullException.ThrowIfNull(map);
        switch (IntoChatOSNames.CanonicalTopology(topology))
        {
            case IntoChatOSNames.TopologyCloud:
                if (map.Cloud.TryGetValue(role, out var cloudOnly)) { yield return cloudOnly; }
                break;

            case IntoChatOSNames.TopologyLocalCloud:
                if (map.Device.TryGetValue(role, out var first)) { yield return first; }
                if (map.Cloud.TryGetValue(role, out var second) && second != first) { yield return second; }
                break;

            default:
                if (map.Device.TryGetValue(role, out var deviceOnly)) { yield return deviceOnly; }
                else if (map.Cloud.TryGetValue(role, out var cloudFallback)) { yield return cloudFallback; }
                break;
        }
    }

    internal static IEnumerable<ModelId> Candidates(RoleMap map, string? topology, ModelRole role)
    {
        if (string.IsNullOrWhiteSpace(topology))
        {
            var seen = default(ModelId?);
            if (map.Device.TryGetValue(role, out var device))
            {
                seen = device;
                yield return device;
            }
            if (map.Cloud.TryGetValue(role, out var cloud) && cloud != seen)
            {
                yield return cloud;
            }
            yield break;
        }

        foreach (var id in Deployment(map, topology, role))
        {
            yield return id;
        }
    }
}
