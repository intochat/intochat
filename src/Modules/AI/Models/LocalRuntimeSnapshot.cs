using System.Collections.Immutable;
using IntoChat.OS.Modules.Devices;

namespace IntoChat.OS.Modules.AI.Models;

internal sealed record InstalledLocalModel(ILocalRuntime Runtime, RuntimeStatus Probe, ModelCard Card);

internal sealed record ProviderProbeState(bool AnyReachable, Uri? FirstEndpoint);

internal sealed record LocalRuntimeSnapshot(
    ImmutableArray<ModelCard> Cards,
    ImmutableDictionary<string, InstalledLocalModel> InstalledById,
    ImmutableDictionary<AiProvider, ProviderProbeState> ProviderProbes)
{
    internal static LocalRuntimeSnapshot Empty { get; } = new(
        [.. KnownModels.All],
        ImmutableDictionary<string, InstalledLocalModel>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase),
        ImmutableDictionary<AiProvider, ProviderProbeState>.Empty);

    internal bool TryGetInstalled(string modelId, out InstalledLocalModel installed)
        => InstalledById.TryGetValue(modelId, out installed!);

    internal bool IsProviderReachable(AiProvider provider, out Uri? firstEndpoint)
    {
        if (ProviderProbes.TryGetValue(provider, out var state) && state.AnyReachable)
        {
            firstEndpoint = state.FirstEndpoint;
            return true;
        }

        firstEndpoint = null;
        return false;
    }

    internal bool AnyDeviceChatReachable()
        => ProviderProbes.Any(static entry => LocalRuntimeInventory.IsDeviceChatProvider(entry.Key) && entry.Value.AnyReachable);
}
