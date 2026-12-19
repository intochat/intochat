using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.Modules.AI.Models.ModelPolicyTables;

namespace IntoChat.OS.Modules.AI.Models;

internal static partial class ModelDecisionPolicy
{
    internal const string NoKeyReason = "Add a key in API keys";
    internal const string NotInstalledReason = "Not installed";
    internal const string OllamaNotRunningReason = "Ollama is not running";
    internal const string FoundryNotAvailableReason = "Foundry Local is not available";
    internal const string LlamaCppNotAvailableReason = "llama.cpp is not available";
    internal const string NotConfiguredReason = "Not configured";

    internal static void ApplyTopologyDefaults(AIOptions ai, IConfiguration? configuration)
    {
        ArgumentNullException.ThrowIfNull(ai);
        if (configuration is null) { return; }
        ApplyTopologyDefaults(ai, configuration[IntoChatOSNames.TopologyKey], configuration[IntoChatOSNames.LocalModelKey]);
    }

    internal static void ApplyTopologyDefaults(AIOptions ai, string? rawTopology, string? localModel)
    {
        ArgumentNullException.ThrowIfNull(ai);
        if (string.IsNullOrWhiteSpace(rawTopology)) { return; }
        if (IntoChatOSNames.CanonicalTopology(rawTopology) is not (IntoChatOSNames.TopologyLocal or IntoChatOSNames.TopologyLocalCloud))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(ai.Ollama.Endpoint)) { ai.Ollama.Endpoint = IntoChatOSNames.LocalOllamaEndpoint; }
        var cleanedModel = Clean(localModel);
        if (cleanedModel is not null && !ai.Roles.Device.ContainsKey(ModelRole.Chat))
        {
            ai.Roles.Device[ModelRole.Chat] = KnownModels.Find(cleanedModel)?.Id.Value ?? cleanedModel;
        }
    }

    internal static RoleMap EffectiveRoles(AIOptions configuration, UserSettingsState? person)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var baseMap = RoleMaps.For(configuration);
        if (person is null) { return baseMap; }

        var device = baseMap.Device.ToBuilder();
        var cloud = baseMap.Cloud.ToBuilder();
        var profileNames = configuration.ModelProfiles.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changed = false;

        foreach (var role in Enum.GetValues<ModelRole>())
        {
            if (person.RoleOf(role) is { Value.Length: > 0 } chosen)
            {
                ApplyPersonRole(role, chosen, profileNames, baseMap.Device.IsEmpty, device, cloud);
                changed = true;
            }
        }

        return changed ? new RoleMap(device.ToImmutable(), cloud.ToImmutable()) : baseMap;
    }

    internal static bool NeedsLocalProbeForExplicit(string? explicitKey, AIOptions configuration, ProviderReadiness readiness, bool requiresTools)
    {
        if (string.IsNullOrWhiteSpace(explicitKey) || (requiresTools && DeviceModelRef.TryParse(explicitKey, out _)))
        {
            return true;
        }

        var profileNames = configuration.ModelProfiles.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!StoredModel.TryParse(explicitKey, profileNames, out var kind, out var parsedValue))
        {
            return true;
        }

        return kind switch
        {
            StoredModelKind.DeviceRoute => false,
            StoredModelKind.InferenceNode or StoredModelKind.OllamaTag => true,
            StoredModelKind.Card => NeedsLocalProbeForProvider(KnownModels.Find(parsedValue)!.Provider, readiness),
            StoredModelKind.Profile when TryFindProfile(configuration, parsedValue, out var matchedName, out var profile)
                => NeedsLocalProbeForProvider(ParseProvider(Clean(profile.Provider) ?? throw new ArgumentException($"Model profile '{matchedName}' requires a provider.")), readiness),
            _ => true,
        };
    }

    internal static (bool Ready, string? Reason) CheckCardAvailability(ModelCard card, AIOptions configuration, LocalRuntimeSnapshot local, ProviderReadiness readiness)
        => ModelAvailabilityEvaluator.CheckCardAvailability(card, configuration, local, readiness);

    internal static ModelAvailability[] EvaluateAvailability(AIOptions configuration, LocalRuntimeSnapshot local, ProviderReadiness readiness, IEnumerable<ModelCard>? deviceRouteCards = null)
        => ModelAvailabilityEvaluator.EvaluateAvailability(configuration, local, readiness, deviceRouteCards);

    internal static ModelDecision Decide(
        ModelRole role,
        ModelSelection? turn,
        UserSettingsState? person,
        AIOptions configuration,
        string? topology,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness,
        bool requiresTools = false)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(readiness);

        turn ??= new();
        var turnKey = Clean(turn.Model);
        var personKey = turnKey is null ? Clean(person?.RoleOf(role)?.Value) : null;
        var inherit = turnKey is null && personKey is null;
        var reasoning = Clean(turn.Reasoning) ?? (inherit ? Clean(configuration.Reasoning) : null);
        var maxTokens = turn.MaxOutputTokens ?? (inherit ? configuration.MaxOutputTokens : null);

        if (turnKey is not null || personKey is not null)
        {
            return DecideExplicitChoice(role, turnKey ?? personKey!, turnKey is not null, turn, configuration, topology, local, readiness, reasoning, maxTokens, requiresTools);
        }

        return DecideFromDeploymentAndCatalog(role, turn, configuration, topology, local, readiness, reasoning, maxTokens, requiresTools);
    }

    internal static ModelDecision ResolveCloudFallback(
        ModelRole role,
        ModelSelection? selection,
        bool requiresTools,
        AIOptions configuration,
        string? topology,
        LocalRuntimeSnapshot local,
        ProviderReadiness readiness,
        string? deviceModelId = null,
        string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(readiness);

        var fallbackTurn = new ModelSelection(null, selection?.Reasoning, selection?.MaxOutputTokens);
        var reasoning = Clean(selection?.Reasoning) ?? Clean(configuration.Reasoning);
        var maxTokens = selection?.MaxOutputTokens ?? configuration.MaxOutputTokens;
        var profileNames = configuration.ModelProfiles.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var decision = TryResolveCloudChoice(configuration.Roles.ToRoleMap().Cloud, role, fallbackTurn, profileNames, configuration, local, readiness, reasoning, maxTokens, requiresTools)
            ?? TryResolveCloudChoice(KnownModels.Defaults.Cloud, role, fallbackTurn, profileNames, configuration, local, readiness, reasoning, maxTokens, requiresTools)
            ?? Decide(role, fallbackTurn, null, configuration, topology, local, readiness, requiresTools);

        return decision with { FallbackFromDeviceModelId = deviceModelId, FallbackReason = reason };
    }

    internal static ResolvedModel? DecideFrontier(ModelRole role, bool requiresTools, AIOptions configuration, LocalRuntimeSnapshot local, ProviderReadiness readiness, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(readiness);

        var log = logger ?? NullLogger.Instance;
        var reasoning = Clean(configuration.Reasoning);
        var maxTokens = configuration.MaxOutputTokens;
        var needed = RoleNeeds.Of(role) | (requiresTools ? Abilities.Tools : Abilities.None);
        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var card in GatherFrontierCandidates(role, configuration, local))
        {
            if (!LocalRuntimeInventory.IsCloudChatProvider(card.Provider) || (card.Can & needed) != needed || !tried.Add(card.Id.Value))
            {
                continue;
            }
            if (!CheckCardAvailability(card, configuration, local, readiness).Ready) { continue; }
            if (TryResolveFrontierCard(card, configuration, local, readiness, reasoning, maxTokens, requiresTools, log) is { } resolved)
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

    internal static ModelDescriptor Describe(ResolvedModel model, AIOptions configuration)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(configuration);

        var profile = model.Profile is not null ? configuration.ModelProfiles.GetValueOrDefault(model.Profile) : null;
        if (profile?.ContextWindowTokens is <= 0 || profile?.MaximumOutputTokens is <= 0 || profile?.MaximumOutputTokens > profile?.ContextWindowTokens)
        { throw new ArgumentException("Configured model token limits must be positive and output cannot exceed context."); }
        if (profile?.AllowedReasoning?.Any(static value => !AllowedReasoningValues.Contains(value)) == true)
        { throw new ArgumentException("AllowedReasoning contains an unsupported reasoning value."); }

        var card = KnownModels.Find(model.Model);
        if (card is not null && card.Provider != model.Provider) { card = null; }
        CapabilitySupport Support(Abilities capability) => model.Capabilities.HasFlag(capability)
            ? CapabilitySupport.Supported : profile?.Capabilities is null ? CapabilitySupport.Unknown : CapabilitySupport.Unsupported;

        return new(model.Provider.ToString(), model.Model, model.Profile, model.Revision,
            Support(Abilities.Tools), Support(Abilities.Vision), Support(Abilities.StructuredOutput),
            profile?.ContextWindowTokens ?? card?.ContextWindowTokens, profile?.MaximumOutputTokens,
            SupportFlag(profile?.SupportsTemperature), SupportFlag(profile?.SupportsTopP), profile?.AllowedReasoning?.ToArray());
    }

    internal static ChatOptions CreateOptions(ResolvedModel resolved) => ModelPolicyTables.CreateOptions(resolved);
    internal static string ComputeRevision(ResolvedModel resolved) => ModelPolicyTables.ComputeRevision(resolved);
    internal static void ValidateRevision(ResolvedModel resolved) => ModelPolicyTables.ValidateRevision(resolved);
    internal static ReasoningOptions ToReasoningOptions(string value) => ModelPolicyTables.ToReasoningOptions(value);
    internal static string? Clean(string? value) => ModelPolicyTables.Clean(value);

    private static void ApplyPersonRole(
        ModelRole role, ModelId chosen, HashSet<string> profileNames, bool emptyDeviceBase,
        System.Collections.Immutable.ImmutableDictionary<ModelRole, ModelId>.Builder device,
        System.Collections.Immutable.ImmutableDictionary<ModelRole, ModelId>.Builder cloud)
    {
        var knownCard = KnownModels.Find(chosen.Value);
        var isDeviceChoice = DeviceModelRef.TryParse(chosen, out _) || Connections.IInferenceConnection.TryParseModelId(chosen.Value, out _, out _)
            || knownCard is { Where: Where.Device } || (knownCard is null && StoredModel.TryParse(chosen.Value, profileNames, out var kind, out _)
                && kind is StoredModelKind.DeviceRoute or StoredModelKind.OllamaTag or StoredModelKind.InferenceNode);
        if (isDeviceChoice) { device[role] = chosen; return; }
        cloud[role] = chosen;
        if (!emptyDeviceBase && device.ContainsKey(role)) { device[role] = chosen; }
    }

    private static bool NeedsLocalProbeForProvider(AiProvider provider, ProviderReadiness readiness)
        => LocalRuntimeInventory.IsDeviceProvider(provider)
            || (LocalRuntimeInventory.IsCloudChatProvider(provider) && !readiness.IsCloudConfigured(provider) && readiness.HasHostChatClient && !readiness.AnyCloudConfigured);

    private static ModelDecision DecideExplicitChoice(
        ModelRole role, string explicitKey, bool fromTurn, ModelSelection turn, AIOptions configuration, string? topology,
        LocalRuntimeSnapshot local, ProviderReadiness readiness, string? reasoning, int? maxTokens, bool requiresTools)
    {
        if (requiresTools && DeviceModelRef.TryParse(explicitKey, out var toolDeviceRef))
        { return ResolveCloudFallback(role, turn, requiresTools, configuration, topology, local, readiness, toolDeviceRef.ToModelId().Value, "tools-unsupported"); }
        return ModelDecisionResolution.ResolveExplicit(explicitKey, turn, configuration, local, readiness, reasoning, maxTokens, requiresTools, fromTurn ? nameof(turn) : "person");
    }
}
