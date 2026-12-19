using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;

namespace IntoChat.OS.Modules.AI.Models;

[Neuron("ai.models"), StatelessNeuron]
internal sealed class ModelCatalogNeuron(
    ModelCatalog catalog,
    IGrainFactory? grains = null,
    ILogger<ModelCatalogNeuron>? logger = null) : DigitalBrain.Neurons.Neuron, IModelCatalog
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ModelCatalogNeuron>.Instance;
    private BrainId? TargetBrain => Id.Brain.Value == IModelCatalog.SystemBrain ? null : Id.Brain;

    public Task<ModelCard[]> List(Abilities need = Abilities.None)
        => catalog.List(TargetBrain, need, CancellationToken.None);

    public Task<ModelId> Pick(ModelRole role, ModelId? turn = null)
        => catalog.Pick(TargetBrain, role, turn, ReadPersonSettingsAsync, CancellationToken.None);

    public async Task SetRole(ModelRole role, ModelId model)
    {
        var isDevicesModule = Context.Caller is { Actor: Actor.Module { Id: "devices" }, Brain: var callerBrain } && callerBrain == Id.Brain;
        if (!isDevicesModule)
        {
            EnforceOwnerOrTrustedShell("SetRole", "Only the brain owner may change model roles.", "Only the person or a built-in shell screen may change model roles.");
        }
        if (TargetBrain is null) { throw new InvalidOperationException("Setting a model role requires a brain scope."); }

        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        await Brain.Get<IUserSettings>(new NeuronId(Id.Brain, "os.settings", "settings")).SetRole(role, model).ConfigureAwait(true);
    }

    public Task<RoleMap> Roles() => catalog.Roles(TargetBrain, ReadPersonSettingsAsync, CancellationToken.None);

    public Task<ModelAvailability[]> Availability() => catalog.Availability(TargetBrain, CancellationToken.None);

    public async Task SaveProviderCredential(string provider, string credentialValue)
    {
        EnforceOwnerOrTrustedShell("SaveProviderCredential", "Only the brain owner may store provider credentials.", "Only the person or a built-in shell screen may save provider credentials.");
        if (TargetBrain is not { Value: var brainId }) { throw new InvalidOperationException("Provider credentials require a brain scope."); }
        if (string.IsNullOrWhiteSpace(provider)) { throw new ArgumentException("A provider identifier is required.", nameof(provider)); }

        var normalized = provider.Trim().ToLowerInvariant();
        if (!BrainEntries.KeyedProviderIds.Contains(normalized, StringComparer.Ordinal) && !BrainEntries.WebSearchKeyIds.Contains(normalized, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unsupported key-based provider '{provider}'.", nameof(provider));
        }
        if (string.IsNullOrWhiteSpace(credentialValue)) { throw new ArgumentException("A non-empty credential value is required.", nameof(credentialValue)); }
        if (grains is null) { throw new InvalidOperationException("Platform entry storage is unavailable in this host."); }

        await grains.GetGrain<IBrainEntries>(brainId).Put(BrainEntries.ProviderEntry(normalized), EntryKind.Secret, credentialValue.Trim()).ConfigureAwait(true);
    }

    private void EnforceOwnerOrTrustedShell(string operation, string agentMessage, string appMessage)
    {
        if (Context.Caller is not { } caller) { return; }
        if (caller.Actor is Actor.Agent) { throw new RuleViolationException(new Rejected(operation, ["owner-only"], [agentMessage])); }
        if (CallerRules.IsApp(caller, out _) && !IsTrustedShellCaller(caller, TargetBrain?.Value)) { throw new UnauthorizedAccessException(appMessage); }
    }

    private async Task<UserSettingsState?> ReadPersonSettingsAsync(CancellationToken _)
    {
        if (TargetBrain is null) { return null; }
        try
        {
            return await Brain.Get<IUserSettings>(new NeuronId(Id.Brain, "os.settings", "settings")).Read().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "User settings for brain '{BrainId}' are unavailable; skipping person role override.", Id.Brain.Value);
            return null;
        }
    }

    private static bool IsTrustedShellCaller(Caller caller, string? brain)
        => brain is not null
            && string.Equals(caller.Brain.Value, brain, StringComparison.Ordinal)
            && caller.Actor is Actor.App { Key: var appId }
            && appId.StartsWith("app.", StringComparison.Ordinal);
}
