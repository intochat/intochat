using DigitalBrain;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using Microsoft.Extensions.AI;

namespace IntoChat.ComputeFabric.Domain;

public sealed class ComputeWaterfallRouter(
    IComputeBackend? tier0LocalGpu = null,
    IComputeBackend? tier1PersonalPair = null,
    IComputeBackend? tier1SovereignMesh = null,
    IDeviceChatRoute? tier2CloudRelayRoute = null,
    Func<BrainId, CancellationToken, ValueTask<ComputeState?>>? budgetReader = null,
    IComputeBackend? tier2ConfidentialEnclave = null) : IDeviceChatRoute
{
    public const string PairDeviceAlias = "nvidia-pair";
    public const string MeshDeviceAlias = "sovereign-mesh";
    public const string ConfidentialEnclaveAlias = "confidential-tee";

    public async Task<ModelCard[]> Models(BrainId owner, CancellationToken ct = default)
    {
        var cards = new List<ModelCard>();
        await AppendBackendModelsAsync(cards, tier1PersonalPair, PairDeviceAlias, "nvidia-pair", "PAIR · ", useDefaultWhenEmpty: false, ct).ConfigureAwait(false);
        await AppendBackendModelsAsync(cards, tier1SovereignMesh, MeshDeviceAlias, "sovereign-mesh", "Mesh · ", useDefaultWhenEmpty: true, ct).ConfigureAwait(false);

        if (tier2CloudRelayRoute is not null && !await IsPaidTier2BudgetExceededAsync(owner, ct).ConfigureAwait(false))
        {
            var relayCards = await tier2CloudRelayRoute.Models(owner, ct).ConfigureAwait(false);
            cards.AddRange(relayCards);
        }

        return [.. cards];
    }

    public async Task<IChatClient?> Chat(BrainId owner, DeviceModelRef model, CancellationToken ct = default)
    {
        if (string.Equals(model.Device, PairDeviceAlias, StringComparison.OrdinalIgnoreCase) && tier1PersonalPair is not null)
        {
            return new WaterfallChatClient(owner, model.Model.Value, [tier1PersonalPair], null, null, model, null);
        }

        if (string.Equals(model.Device, MeshDeviceAlias, StringComparison.OrdinalIgnoreCase) && tier1SovereignMesh is not null)
        {
            return new WaterfallChatClient(owner, model.Model.Value, [tier1SovereignMesh], null, null, model, null);
        }

        if (string.Equals(model.Device, ConfidentialEnclaveAlias, StringComparison.OrdinalIgnoreCase) && tier2ConfidentialEnclave is not null)
        {
            await EnsureTier2BudgetAsync(owner, ct).ConfigureAwait(false);
            return new WaterfallChatClient(owner, model.Model.Value, [], tier2ConfidentialEnclave, null, model, budgetReader);
        }

        if (tier2CloudRelayRoute is not null)
        {
            await EnsureTier2BudgetAsync(owner, ct).ConfigureAwait(false);
            return await tier2CloudRelayRoute.Chat(owner, model, ct).ConfigureAwait(false);
        }

        return null;
    }

    public IChatClient CreateUnifiedWaterfallClient(BrainId owner, string modelId)
    {
        var freeTiers = new List<IComputeBackend>(3);
        if (tier0LocalGpu is not null) { freeTiers.Add(tier0LocalGpu); }
        if (tier1PersonalPair is not null) { freeTiers.Add(tier1PersonalPair); }
        if (tier1SovereignMesh is not null) { freeTiers.Add(tier1SovereignMesh); }

        return new WaterfallChatClient(
            owner,
            modelId,
            freeTiers,
            tier2ConfidentialEnclave,
            tier2CloudRelayRoute,
            new DeviceModelRef("cloud", new ModelId(modelId)),
            budgetReader);
    }

    private static async Task AppendBackendModelsAsync(
        List<ModelCard> cards,
        IComputeBackend? backend,
        string alias,
        string providerTag,
        string titlePrefix,
        bool useDefaultWhenEmpty,
        CancellationToken ct)
    {
        if (backend is null) { return; }
        var health = await backend.ProbeAsync(ct).ConfigureAwait(false);
        if (!health.Reachable) { return; }

        var models = useDefaultWhenEmpty && health.AvailableModels.Length == 0 ? ["default"] : health.AvailableModels;
        foreach (var modelId in models)
        {
            var id = new DeviceModelRef(alias, new ModelId(modelId)).ToModelId();
            if (DeviceModelRef.TryParse(id, out _))
            {
                cards.Add(new ModelCard(id, AiProvider.Device, providerTag, $"{titlePrefix}{modelId}", Where.Device, Abilities.Text, Tier.Balanced));
            }
        }
    }

    private async Task EnsureTier2BudgetAsync(BrainId owner, CancellationToken ct)
    {
        if (await IsPaidTier2BudgetExceededAsync(owner, ct).ConfigureAwait(false))
        {
            var state = await budgetReader!(owner, ct).ConfigureAwait(false);
            throw new MonthlyComputeBudgetExceededException(state!.SpentMicros, state.MonthlyBudgetMicros);
        }
    }

    private async ValueTask<bool> IsPaidTier2BudgetExceededAsync(BrainId owner, CancellationToken ct)
    {
        if (budgetReader is null)
        {
            return false;
        }

        var state = await budgetReader(owner, ct).ConfigureAwait(false);
        return state is { BudgetExceeded: true };
    }
}
