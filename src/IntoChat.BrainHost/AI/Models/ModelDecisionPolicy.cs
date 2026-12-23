using IntoChat.Modules.AI.Inference;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.Modules.AI.Models.ModelPolicyTables;

namespace IntoChat.Modules.AI.Models;

internal static partial class ModelDecisionPolicy
{
    internal const string NoKeyReason = "Add a key in API keys";
    internal const string NotInstalledReason = "Not installed";
    internal const string OllamaNotRunningReason = "Ollama is not running";
    internal const string FoundryNotAvailableReason = "Foundry Local is not available";
    internal const string LlamaCppNotAvailableReason = "llama.cpp is not available";
    internal const string NotConfiguredReason = "Not configured";

    private static readonly IReadOnlySet<string> EmptyProfiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    internal static RoleMap EffectiveRoles(UserSettingsState? person)
    {
        var baseMap = RoleMaps.Defaults;
        if (person is null) { return baseMap; }

        var device = baseMap.Device.ToBuilder();
        var cloud = baseMap.Cloud.ToBuilder();
        var changed = false;

        foreach (var role in Enum.GetValues<ModelRole>())
        {
            if (person.RoleOf(role) is { Value.Length: > 0 } chosen)
            {
                ApplyPersonRole(role, chosen, baseMap.Device.IsEmpty, device, cloud);
                changed = true;
            }
        }

        return changed ? new RoleMap(device.ToImmutable(), cloud.ToImmutable()) : baseMap;
    }

    internal static bool NeedsLocalProbeForExplicit(string? explicitKey, ProviderReadiness readiness, bool requiresTools)
    {
        if (string.IsNullOrWhiteSpace(explicitKey) || (requiresTools && DeviceModelRef.TryParse(explicitKey, out _)))
        {
            return true;
        }

        if (!StoredModel.TryParse(explicitKey, EmptyProfiles, out var kind, out var parsedValue))
        {
            return true;
        }

        return kind switch
        {
            StoredModelKind.DeviceRoute => false,
            StoredModelKind.InferenceNode or StoredModelKind.OllamaTag => true,
            StoredModelKind.Card => NeedsLocalProbeForProvider(KnownModels.Find(parsedValue)!.Provider, readiness),
            _ => true,
        };
    }

    internal static (bool Ready, string? Reason) CheckCardAvailability(ModelCard card, LocalRuntimeSnapshot local, ProviderReadiness readiness)
        => ModelAvailabilityEvaluator.CheckCardAvailability(card, local, readiness);

    internal static ModelAvailability[] EvaluateAvailability(LocalRuntimeSnapshot local, ProviderReadiness readiness, IEnumerable<ModelCard>? deviceRouteCards = null)
        => ModelAvailabilityEvaluator.EvaluateAvailability(local, readiness, deviceRouteCards);

    internal static ModelDecision Decide(
        ModelRole role,
        ModelSelection? turn,
        UserSettingsState? person,
        string? topology,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness,
        bool requiresTools = false)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(readiness);

        turn ??= new();
        var turnKey = Clean(turn.Model);
        var personKey = turnKey is null ? Clean(person?.RoleOf(role)?.Value) : null;
        var reasoning = Clean(turn.Reasoning);
        var maxTokens = turn.MaxOutputTokens;

        if (turnKey is not null || personKey is not null)
        {
            return DecideExplicitChoice(role, turnKey ?? personKey!, turnKey is not null, turn, topology, local, readiness, reasoning, maxTokens, requiresTools);
        }

        return DecideFromCatalog(role, topology, local, readiness, reasoning, maxTokens, requiresTools);
    }

    internal static ModelDecision ResolveCloudFallback(
        ModelRole role,
        ModelSelection? selection,
        bool requiresTools,
        string? topology,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness,
        string? deviceModelId = null,
        string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(readiness);

        var fallbackTurn = new ModelSelection(null, selection?.Reasoning, selection?.MaxOutputTokens);
        var reasoning = Clean(selection?.Reasoning);
        var maxTokens = selection?.MaxOutputTokens;

        var decision = TryResolveCloudChoice(KnownModels.Defaults.Cloud, role, fallbackTurn, local, readiness, reasoning, maxTokens, requiresTools)
            ?? Decide(role, fallbackTurn, null, topology, local, readiness, requiresTools);

        return decision with { FallbackFromDeviceModelId = deviceModelId, FallbackReason = reason };
    }

    internal static ResolvedModel? DecideFrontier(ModelRole role, bool requiresTools, LocalRuntimeSnapshot local, ProviderReadiness readiness, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(readiness);

        var log = logger ?? NullLogger.Instance;
        var needed = RoleNeeds.Of(role) | (requiresTools ? Abilities.Tools : Abilities.None);
        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var card in GatherFrontierCandidates(role, local))
        {
            if (!LocalRuntimeInventory.IsCloudChatProvider(card.Provider) || (card.Can & needed) != needed || !tried.Add(card.Id.Value))
            {
                continue;
            }
            if (!CheckCardAvailability(card, local, readiness).Ready) { continue; }
            if (TryResolveFrontierCard(card, local, readiness, reasoning: null, maxTokens: null, requiresTools, log) is { } resolved)
            {
                return resolved;
            }
        }

        return null;
    }

    internal static VoiceRoleSelection SelectTalkBinding(RoleMap roles, string? topology)
        => ModelAvailabilityEvaluator.SelectTalkBinding(roles, topology);

    internal static string? DescribeMissingVoiceRole(RoleMap roles, string? topology, ModelRole role)
        => ModelAvailabilityEvaluator.DescribeMissingVoiceRole(roles, topology, role);

    internal static ModelDescriptor Describe(ResolvedModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var card = KnownModels.Find(model.Model);
        if (card is not null && card.Provider != model.Provider) { card = null; }
        CapabilitySupport Support(Abilities capability) => model.Capabilities.HasFlag(capability)
            ? CapabilitySupport.Supported : CapabilitySupport.Unknown;

        return new(model.Provider.ToString(), model.Model, model.Profile, model.Revision,
            Support(Abilities.Tools), Support(Abilities.Vision), Support(Abilities.StructuredOutput),
            card?.ContextWindowTokens, null, CapabilitySupport.Unknown, CapabilitySupport.Unknown, null);
    }

    internal static ChatOptions CreateOptions(ResolvedModel resolved) => ModelPolicyTables.CreateOptions(resolved);
    internal static string ComputeRevision(ResolvedModel resolved) => ModelPolicyTables.ComputeRevision(resolved);
    internal static void ValidateRevision(ResolvedModel resolved) => ModelPolicyTables.ValidateRevision(resolved);
    internal static ReasoningOptions ToReasoningOptions(string value) => ModelPolicyTables.ToReasoningOptions(value);
    internal static string? Clean(string? value) => ModelPolicyTables.Clean(value);

    private static void ApplyPersonRole(
        ModelRole role, ModelId chosen, bool emptyDeviceBase,
        System.Collections.Immutable.ImmutableDictionary<ModelRole, ModelId>.Builder device,
        System.Collections.Immutable.ImmutableDictionary<ModelRole, ModelId>.Builder cloud)
    {
        var knownCard = KnownModels.Find(chosen.Value);
        var isDeviceChoice = DeviceModelRef.TryParse(chosen, out _) || Connections.IInferenceConnection.TryParseModelId(chosen.Value, out _, out _)
            || knownCard is { Where: Where.Device } || (knownCard is null && StoredModel.TryParse(chosen.Value, EmptyProfiles, out var kind, out _)
                && kind is StoredModelKind.DeviceRoute or StoredModelKind.OllamaTag or StoredModelKind.InferenceNode);
        if (isDeviceChoice) { device[role] = chosen; return; }
        cloud[role] = chosen;
        if (!emptyDeviceBase && device.ContainsKey(role)) { device[role] = chosen; }
    }

    private static bool NeedsLocalProbeForProvider(AiProvider provider, ProviderReadiness readiness)
        => LocalRuntimeInventory.IsDeviceProvider(provider)
            || (LocalRuntimeInventory.IsCloudChatProvider(provider) && !readiness.IsCloudConfigured(provider) && readiness.HasHostChatClient && !readiness.AnyCloudConfigured);

    private static ModelDecision DecideExplicitChoice(
        ModelRole role, string explicitKey, bool fromTurn, ModelSelection turn, string? topology,
        LocalRuntimeSnapshot local, ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools)
    {
        if (requiresTools && DeviceModelRef.TryParse(explicitKey, out var toolDeviceRef))
        { return ResolveCloudFallback(role, turn, requiresTools, topology, local, readiness, toolDeviceRef.ToModelId().Value, "tools-unsupported"); }
        return ModelDecisionResolution.ResolveExplicit(explicitKey, local, readiness, reasoning, maxTokens, requiresTools, fromTurn ? nameof(turn) : "person");
    }
}
