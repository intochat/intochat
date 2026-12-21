using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;

namespace IntoChat.OS.Modules.Devices;

internal static class DeviceNeuronHelpers
{
    internal sealed record RuntimeSnapshot(
        ILocalRuntime Runtime,
        RuntimeStatus Probe,
        ModelCard[] Installed,
        HashSet<ModelId> Loaded,
        ModelCard[] Catalog);

    internal static DeviceModel[] BuildDeviceModels(RuntimeSnapshot[] results, Install[] queue, Hardware hw)
    {
        var activeByModel = queue
            .Where(static e => DeviceNeuron.IsActiveState(e.State))
            .ToDictionary(static e => e.Model.Value, StringComparer.OrdinalIgnoreCase);
        var models = new List<DeviceModel>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var snapshot in results)
        {
            AppendInstalledAndCatalogModels(snapshot, activeByModel, hw, models, seen);
        }

        AppendRemainingQueuedModels(queue, hw, models, seen);
        return [.. models];
    }

    private static void AppendInstalledAndCatalogModels(
        RuntimeSnapshot snapshot,
        Dictionary<string, Install> activeByModel,
        Hardware hw,
        List<DeviceModel> models,
        HashSet<string> seen)
    {
        foreach (var card in snapshot.Installed)
        {
            if (!seen.Add(card.Id.Value)) { continue; }
            var state = activeByModel.TryGetValue(card.Id.Value, out var queued)
                ? queued.State
                : snapshot.Loaded.Contains(card.Id) ? InstallState.Loaded : InstallState.Ready;
            models.Add(new DeviceModel(card, snapshot.Runtime.Id, state, HardwareReadinessTierEvaluator.EvaluateModelFit(card, hw)));
        }

        foreach (var card in snapshot.Catalog)
        {
            if (!seen.Add(card.Id.Value)) { continue; }
            var state = activeByModel.TryGetValue(card.Id.Value, out var queued) ? queued.State : InstallState.Available;
            models.Add(new DeviceModel(card, snapshot.Runtime.Id, state, HardwareReadinessTierEvaluator.EvaluateModelFit(card, hw)));
        }
    }

    private static void AppendRemainingQueuedModels(Install[] queue, Hardware hw, List<DeviceModel> models, HashSet<string> seen)
    {
        foreach (var entry in queue)
        {
            if (!DeviceNeuron.IsActiveState(entry.State) || !seen.Add(entry.Model.Value)) { continue; }
            var card = KnownModels.Find(entry.Model.Value)
                ?? new ModelCard(entry.Model, AiProvider.Ollama, entry.Runtime.Value, entry.Model.Value, Where.Device, Abilities.Text, Tier.Balanced, Bytes: entry.TotalBytes > 0 ? entry.TotalBytes : null);
            models.Add(new DeviceModel(card, entry.Runtime, entry.State, HardwareReadinessTierEvaluator.EvaluateModelFit(card, hw)));
        }
    }

    internal static ModelRole? FindAssignedRole(RoleMap roles, ModelId model)
    {
        foreach (var (role, assigned) in roles.Device)
        {
            if (string.Equals(assigned.Value, model.Value, StringComparison.OrdinalIgnoreCase)) { return role; }
        }

        foreach (var (role, assigned) in roles.Cloud)
        {
            if (string.Equals(assigned.Value, model.Value, StringComparison.OrdinalIgnoreCase)) { return role; }
        }

        return null;
    }

    internal static DeviceNeuron.ResolvedModel? ResolveFromKnownModels(ILocalRuntime[] runtimes, ModelId model)
    {
        if (KnownModels.Find(model.Value) is not { } known) { return null; }

        var expectedRuntimeId = known.Provider switch
        {
            AiProvider.FoundryLocal => "foundry-local",
            AiProvider.Ollama => "ollama",
            AiProvider.SherpaOnnx => "sherpa-onnx",
            AiProvider.LlamaCpp => "llama-cpp",
            _ => null,
        };
        var owner = expectedRuntimeId is null
            ? null
            : runtimes.FirstOrDefault(r => string.Equals(r.Id.Value, expectedRuntimeId, StringComparison.OrdinalIgnoreCase));
        return owner is not null ? new DeviceNeuron.ResolvedModel(owner, known, IsInstalled: false) : null;
    }
}
