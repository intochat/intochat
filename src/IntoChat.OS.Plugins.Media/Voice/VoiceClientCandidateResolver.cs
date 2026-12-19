using DigitalBrain;
using DigitalBrain.Brains;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

internal sealed class VoiceClientCandidateResolver(
    LocalRuntimeInventory inventory,
    string? topology,
    ILogger? logger)
{
    public async Task<IReadOnlyList<ModelCard>> OrderedCandidatesAsync(
        IModelCatalog catalog, string brain, ModelRole role, Abilities ability, CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<ModelCard>();
        LocalRuntimeSnapshot? localSnapshot = null;

        await AddPrimaryPickAsync(catalog, brain, role, ability, seen, list, s => localSnapshot = s, () => localSnapshot, ct).ConfigureAwait(false);
        await AddRoleMapCandidatesAsync(catalog, brain, role, ability, seen, list, s => localSnapshot = s, () => localSnapshot, ct).ConfigureAwait(false);
        await AddPresetAndDefaultFallbacksAsync(brain, role, ability, seen, list, s => localSnapshot = s, () => localSnapshot, ct).ConfigureAwait(false);
        return list;
    }

    private async Task AddPrimaryPickAsync(
        IModelCatalog catalog, string brain, ModelRole role, Abilities ability,
        HashSet<string> seen, List<ModelCard> list, Action<LocalRuntimeSnapshot> setSnap, Func<LocalRuntimeSnapshot?> getSnap, CancellationToken ct)
    {
        try
        {
            var picked = await catalog.Pick(role).WaitAsync(ct).ConfigureAwait(false);
            await TryAddIdAsync(picked.Value, brain, ability, seen, list, setSnap, getSnap, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Primary catalog Pick for {Role} did not yield a model; evaluating ordered fallbacks.", role);
        }
    }

    private async Task AddRoleMapCandidatesAsync(
        IModelCatalog catalog, string brain, ModelRole role, Abilities ability,
        HashSet<string> seen, List<ModelCard> list, Action<LocalRuntimeSnapshot> setSnap, Func<LocalRuntimeSnapshot?> getSnap, CancellationToken ct)
    {
        try
        {
            var roles = await catalog.Roles().WaitAsync(ct).ConfigureAwait(false);
            foreach (var id in RoleMaps.Candidates(roles, topology, role))
            {
                await TryAddIdAsync(id.Value, brain, ability, seen, list, setSnap, getSnap, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "RoleMaps enumeration for {Role} skipped.", role);
        }
    }

    private async Task AddPresetAndDefaultFallbacksAsync(
        string brain, ModelRole role, Abilities ability,
        HashSet<string> seen, List<ModelCard> list, Action<LocalRuntimeSnapshot> setSnap, Func<LocalRuntimeSnapshot?> getSnap, CancellationToken ct)
    {
        var preset = IntoChatOSNames.UsesLocalModuleDefaults(topology) ? ModelPreset.LocalSelfHosted : ModelPreset.AzureFoundryDefault;
        if (preset.Roles.TryGetValue(role, out var presetModel))
        {
            await TryAddIdAsync(presetModel.Value, brain, ability, seen, list, setSnap, getSnap, ct).ConfigureAwait(false);
        }

        if (role != ModelRole.Hear) { return; }
        await TryAddIdAsync(KnownModels.FoundryGpt4oMiniTranscribe.Id.Value, brain, ability, seen, list, setSnap, getSnap, ct).ConfigureAwait(false);
        await TryAddIdAsync(KnownModels.FoundryGpt4oTranscribe.Id.Value, brain, ability, seen, list, setSnap, getSnap, ct).ConfigureAwait(false);
        await TryAddIdAsync(KnownModels.Gpt4oMiniTranscribe.Id.Value, brain, ability, seen, list, setSnap, getSnap, ct).ConfigureAwait(false);
        await TryAddIdAsync(KnownModels.Gpt4oTranscribe.Id.Value, brain, ability, seen, list, setSnap, getSnap, ct).ConfigureAwait(false);
    }

    private async Task TryAddIdAsync(
        string? rawId, string brain, Abilities ability, HashSet<string> seen, List<ModelCard> list,
        Action<LocalRuntimeSnapshot> setSnap, Func<LocalRuntimeSnapshot?> getSnap, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawId) || !seen.Add(rawId.Trim())) { return; }
        var trimmed = rawId.Trim();
        var card = KnownModels.Find(trimmed);
        if (card is null)
        {
            var snap = getSnap();
            if (snap is null)
            {
                var parsedBrain = BrainScope.IsValidId(brain) ? new BrainId(brain) : (BrainId?)null;
                snap = await inventory.ProbeAsync(parsedBrain, ct).ConfigureAwait(false);
                setSnap(snap);
            }

            card = snap.TryGetInstalled(trimmed, out var installed)
                ? installed.Card
                : snap.Cards.FirstOrDefault(c => string.Equals(c.Id.Value, trimmed, StringComparison.OrdinalIgnoreCase));
        }

        if (card is not null && (card.Can & ability) == ability) { list.Add(card); }
    }
}
