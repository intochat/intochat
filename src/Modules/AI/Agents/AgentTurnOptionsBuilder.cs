using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class AgentTurnOptionsBuilder
{
    public static (ChatOptions Options, ModelDescriptor Descriptor, TurnPlan EffectivePlan) BuildTurnOptions(
        ModelCatalog catalog,
        TurnPlan plan,
        ModelSelection? selection,
        InferenceOptions? settings,
        ResolvedModel resolved,
        List<AITool> activeTools,
        IReadOnlyList<string>? openApps = null)
    {
        ModelDescriptor descriptor;
        var effectivePlan = plan;
        if (resolved.Provider == AiProvider.Host)
        {
            descriptor = new ModelDescriptor(
                resolved.Provider.ToString(), resolved.Model, null, resolved.Revision,
                CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported,
                Temperature: CapabilitySupport.Supported, TopP: CapabilitySupport.Supported);
        }
        else
        {
            descriptor = catalog.Describe(resolved);
            effectivePlan = AgentTurnHelpers.AdaptPlanToModelCapabilities(plan, descriptor);
            InferenceMapping.ValidateRequest(new InferenceRequest([.. effectivePlan.Transcript, effectivePlan.Input], selection, effectivePlan.Options), descriptor);
        }

        var options = InferenceMapping.CreateOptions(resolved, settings, descriptor);
        var card = KnownModels.Find(resolved.Model);
        var modelLabel = card is not null ? $"{card.Name} (`{resolved.Model}`)" : $"`{resolved.Model}`";
        var runtimeBlock = $"[Live OS Runtime]\n- Active model: {modelLabel} (provider: {resolved.Provider}, reasoning: {resolved.Reasoning ?? "default"})\n- Conversation: `{effectivePlan.Conversation}`\n- Open workspace apps: {(openApps is { Count: > 0 } ? string.Join(", ", openApps) : "chat")}";
        options.Instructions = string.IsNullOrWhiteSpace(effectivePlan.Instructions) ? runtimeBlock : effectivePlan.Instructions.Trim() + "\n\n" + runtimeBlock;
        options.Tools = [.. activeTools];
        options.ToolMode = activeTools.Count == 0 ? ChatToolMode.None : ChatToolMode.Auto;
        return (options, descriptor, effectivePlan);
    }

    public static void CopyChatOptions(ChatOptions src, ChatOptions? dst)
    {
        if (dst is null) { return; }
        dst.ModelId = src.ModelId;
        dst.Temperature = src.Temperature;
        dst.TopP = src.TopP;
        dst.MaxOutputTokens = src.MaxOutputTokens;
        dst.Reasoning = src.Reasoning;
        dst.ResponseFormat = src.ResponseFormat;
        dst.AdditionalProperties = src.AdditionalProperties;
        dst.Instructions = src.Instructions;
        dst.Tools = src.Tools;
        dst.ToolMode = src.ToolMode;
    }

    public static void AttachDynamicTools(
        ActiveToolSurface toolSurface,
        TurnPlan effectivePlan,
        ResolvedModel resolved,
        ChatOptions options,
        List<AITool> additionalTools,
        EdgeAuthority? edge,
        ILogger logger)
    {
        var isLocal = resolved.Provider is AiProvider.LlamaCpp or AiProvider.Ollama or AiProvider.Device;
        var inputText = string.Join(" ", effectivePlan.Input.Content.OfType<AiText>().Select(static part => part.Text));
        var hasEngIntent = !isLocal && Resonance.Domain.GiPreflightService.HasEngineeringIntent(inputText);
        var cap = isLocal ? AgentToolSet.LocalModelMaxActiveTools : (hasEngIntent ? ToolBelt.CloudEngineeringMaxActiveTools : ToolBelt.DefaultMaxActiveTools);
        var preferred = hasEngIntent
            ? [.. (effectivePlan.PreferredToolNames ?? []).Concat(ToolBelt.EngineeringBaselineTools).Distinct(StringComparer.Ordinal)]
            : effectivePlan.PreferredToolNames;
        var addedDynamic = false;
        if (toolSurface.RoutableTools.Count > toolSurface.ActiveTools.OfType<AIFunction>().Count()
            && (toolSurface.Meta.Count > 0 || toolSurface.DeferredAppOperationTools.Count > 0 || toolSurface.RoutableTools.Count > cap))
        {
            var searchFn = AgentToolSet.CreateToolsSearchFunction(toolSurface.RoutableTools, toolSurface.ActiveTools, options);
            toolSurface.AllTools.Add(searchFn);
            toolSurface.ActiveTools.Add(searchFn);
            additionalTools.Add(searchFn);
            addedDynamic = true;
        }

        if (toolSurface.Restricted is not null
            && Array.Exists(toolSurface.ContractTypes, static c => c == typeof(IArtCraftStudio))
            && Array.Exists(toolSurface.ContractTypes, static c => string.Equals(c.FullName, "IntoChat.OS.Modules.Mcp.IMcpToolConnection", StringComparison.Ordinal)))
        {
            var activateStudioFn = AgentToolSet.CreateActivateArtCraftStudioFunction(
                toolSurface.Restricted, edge, effectivePlan.Conversation, toolSurface.RoutableTools, toolSurface.AllTools, toolSurface.ActiveTools, additionalTools, options, logger);
            toolSurface.AllTools.Add(activateStudioFn);
            toolSurface.ActiveTools.Add(activateStudioFn);
            additionalTools.Add(activateStudioFn);
            addedDynamic = true;
        }

        if (addedDynamic && toolSurface.ActiveTools.Count > cap)
        {
            ToolBelt.EnforceCap(toolSurface.ActiveTools, effectivePlan.Conversation, effectivePlan.FastPath, preferred, cap);
        }

        options.Tools = [.. toolSurface.ActiveTools];
        options.ToolMode = toolSurface.ActiveTools.Count == 0 ? ChatToolMode.None : ChatToolMode.Auto;
    }

    public static async Task<ResolvedRoleClient?> TryResolveSummarizerAsync(
        ModelCatalog catalog,
        string scopeId,
        ResolvedModel primaryResolved,
        List<ChatMessage> historyMessages,
        TurnCompactionBudget compactionBudget,
        ILogger logger,
        CancellationToken ct)
    {
        var needsSummarizer = historyMessages.Count >= compactionBudget.SummarizeMessageThreshold
            || (historyMessages.Sum(static m => m.Text?.Length ?? 0) / 3) >= compactionBudget.SummarizeThresholdTokens;
        if (!needsSummarizer) { return null; }

        try
        {
            var scopeBrain = BrainScope.IsValidId(scopeId) ? new BrainId(scopeId) : (BrainId?)null;
            var resolved = await catalog.ResolveRoleClientAsync(scopeBrain, ModelRole.Fast, requiresTools: false, ct: ct).ConfigureAwait(false);
            if (resolved is not null && !IsLocalProvider(primaryResolved.Provider) && IsLocalProvider(resolved.Model.Provider))
            {
                resolved.Dispose();
                return null;
            }
            return resolved;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Fast summarizer role client unavailable; falling back to active turn client for compaction.");
            return null;
        }
    }

    private static bool IsLocalProvider(AiProvider provider) =>
        provider is AiProvider.Device or AiProvider.Ollama or AiProvider.LlamaCpp or AiProvider.FoundryLocal;
}
