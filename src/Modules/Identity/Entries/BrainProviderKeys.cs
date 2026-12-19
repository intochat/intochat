using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using IntoChat.OS.Modules.Identity.Contracts.Entries;

namespace IntoChat.OS.Modules.Identity.Entries;

internal sealed class BrainProviderKeys(IGrainFactory grains, EdgeAuthority edge) : IBrainProviderKeys
{
    public async Task<string?> Release(string brainId, string providerId, CancellationToken cancellationToken = default)
    {
        if (!BrainScope.IsValidId(brainId)) { throw new ArgumentException("A brain ID is required.", nameof(brainId)); }
        if (!BrainEntries.KeyedProviderIds.Contains(providerId, StringComparer.Ordinal)
            && !BrainEntries.WebSearchKeyIds.Contains(providerId, StringComparer.Ordinal))
        {
            throw new ArgumentException("Not a key-based provider.", nameof(providerId));
        }

        return await edge.AsKernel(new BrainId(brainId), () => grains.GetGrain<IBrainEntries>(brainId)
            .Release(BrainEntries.ProviderEntry(providerId))
            .WaitAsync(cancellationToken)).ConfigureAwait(false);
    }
}

internal sealed class BrainProviderKeyStatus(IGrainFactory grains, EdgeAuthority edge) : IBrainProviderKeyStatus
{
    public async Task<string[]> Configured(string brainId, CancellationToken cancellationToken = default)
    {
        if (!BrainScope.IsValidId(brainId)) { throw new ArgumentException("A brain ID is required.", nameof(brainId)); }
        if (edge.Current is not { } caller || !string.Equals(caller.Brain.Value, brainId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Key status is readable only for the caller's own brain.");
        }

        var entries = await edge.AsKernel(new BrainId(brainId), () => grains.GetGrain<IBrainEntries>(brainId)
            .List()
            .WaitAsync(cancellationToken)).ConfigureAwait(false);
        var set = entries
            .Where(static entry => entry.IsSet && entry.Kind == EntryKind.Secret && entry.Name.StartsWith(BrainEntries.ProviderPrefix, StringComparison.Ordinal))
            .Select(static entry => entry.Name[BrainEntries.ProviderPrefix.Length..])
            .ToHashSet(StringComparer.Ordinal);
        return [.. BrainEntries.KeyedProviderIds.Concat(BrainEntries.WebSearchKeyIds).Where(set.Contains)];
    }
}
