using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed record ActiveToolSurface(
    List<AIFunction> RoutableTools,
    List<AIFunction> AllTools,
    List<AIFunction> DeferredAppOperationTools,
    List<AITool> ActiveTools,
    NeuronSurface? Restricted,
    IReadOnlyList<AIFunction> Meta,
    Type[] ContractTypes,
    INeuronProxies? OperationProxies,
    IReadOnlyList<string> OpenApps);

internal static class AgentTurnToolInvoker
{
    private static readonly string[] LocalEngineeringBaselineTools =
    [
        "fs_read",
        "fs_edit",
        "fs_glob",
        "fs_grep",
        "os_shell_run",
        "os_shell_which",
        "fs_write",
        "ino_workbench_delegate_mission",
        "ai_brain_memory_search_memory",
    ];

    public static async Task<ActiveToolSurface> BuildSurfaceAsync(
        IServiceProvider services,
        TurnPlan plan,
        EdgeAuthority? edge,
        Func<string, CancellationToken, Task<IReadOnlyList<string>>> readOpenApps,
        ILogger logger,
        CancellationToken ct)
    {
        var surface = services.GetService<NeuronSurface>();
        List<AIFunction> routable = [], all = [], deferredOps = [];
        List<AITool> active = [];
        NeuronSurface? restricted = null;
        IReadOnlyList<AIFunction> meta = [];
        Type[] contractTypes = [];

        if (plan.OnlyTools is null && surface is { CanObserve: true } && AgentTools.AgentCaller(edge, plan.Conversation) is { } agentCaller)
        {
            (restricted, meta, contractTypes) = await PopulateContractToolsAsync(surface, agentCaller, plan, edge, routable, all, logger, ct).ConfigureAwait(false);
        }

        await AppendExplicitAndOnlyToolsAsync(surface, plan, edge, routable, all, logger, ct).ConfigureAwait(false);
        var (operationProxies, openApps) = await AppendOperationToolsAsync(services, plan, edge, readOpenApps, routable, all, deferredOps, logger, ct).ConfigureAwait(false);
        return new ActiveToolSurface(routable, all, deferredOps, active, restricted, meta, contractTypes, operationProxies, openApps);
    }

    public static async Task FinalizeActiveToolsAsync(
        ActiveToolSurface toolSurface, TurnPlan plan, ResolvedModel resolved, EdgeAuthority? edge, ILogger logger, CancellationToken ct)
    {
        if (toolSurface.Restricted is null && toolSurface.RoutableTools.Count == 0 && toolSurface.DeferredAppOperationTools.Count == 0) { return; }
        var useNativeWebSearch = await TryRemoveNativeWebSearchToolsAsync(toolSurface, plan, resolved, edge, logger, ct).ConfigureAwait(false);
        AddDynamicScreenTools(toolSurface, edge, plan.Conversation);
        var (inputText, mergedPreferred, maxCap) = BuildSelectionParameters(plan, resolved);
        if (toolSurface.DeferredAppOperationTools.Count > 0)
        {
            toolSurface.RoutableTools.AddRange(toolSurface.DeferredAppOperationTools);
            toolSurface.AllTools.AddRange(toolSurface.DeferredAppOperationTools);
        }

        List<AITool> pinned = useNativeWebSearch ? [new HostedWebSearchTool()] : [];
        var belt = CapabilityBelt.Select(toolSurface.RoutableTools, inputText, plan.Conversation, plan.FastPath, mergedPreferred, plan.RequireApprovalForWrites, maxCap, pinned);
        toolSurface.ActiveTools.Clear();
        toolSurface.ActiveTools.AddRange(belt.ActiveTools);
    }

    private static async Task<bool> TryRemoveNativeWebSearchToolsAsync(
        ActiveToolSurface toolSurface, TurnPlan plan, ResolvedModel resolved, EdgeAuthority? edge, ILogger logger, CancellationToken ct)
    {
        var enabled = toolSurface.Restricted is not null
            && resolved.Provider == AiProvider.Anthropic
            && Array.Exists(toolSurface.ContractTypes, static c => c == typeof(IWebSearch))
            && await AgentTurnWorkspaceReader.IsNativeWebSearchEnabledAsync(toolSurface.Restricted, edge, plan.Conversation, logger, ct).ConfigureAwait(false);
        if (enabled)
        {
            toolSurface.RoutableTools.RemoveAll(AgentToolSet.IsWebSearchTool);
            toolSurface.AllTools.RemoveAll(AgentToolSet.IsWebSearchTool);
        }

        return enabled;
    }

    private static (string InputText, string[]? MergedPreferred, int MaxCap) BuildSelectionParameters(TurnPlan plan, ResolvedModel resolved)
    {
        var isLocal = AgentTurnOptionsBuilder.IsLocalProvider(resolved.Provider);
        var inputText = string.Join(" ", plan.Input.Content.OfType<AiText>().Select(static part => part.Text));
        var hasEngIntent = Resonance.Domain.GiPreflightService.HasEngineeringIntent(inputText);
        var maxCap = isLocal ? AgentToolSet.LocalModelMaxActiveTools : (hasEngIntent ? ToolBelt.CloudEngineeringMaxActiveTools : ToolBelt.DefaultMaxActiveTools);
        var engSeed = hasEngIntent ? (isLocal ? LocalEngineeringBaselineTools : ToolBelt.EngineeringBaselineTools) : [];
        var mergedSeed = (plan.PreferredToolNames ?? []).Concat(engSeed).Concat(ToolBelt.ReadSticky(plan.Conversation)).Distinct(StringComparer.Ordinal).ToArray();
        return (inputText, mergedSeed.Length > 0 ? mergedSeed : null, maxCap);
    }

    public static async ValueTask<object?> InvokeToolAsync(
        FunctionInvocationContext context, TurnPlan effectivePlan, ResolvedModel activeResolved, ModelDescriptor activeDescriptor,
        ChatOptions initialOptions, IReadOnlyList<ChatMessage> knowledgeMessages, ActiveToolSurface toolSurface, List<AITool> additionalTools,
        EdgeAuthority? edge, bool sensitiveTelemetry, Func<TurnCompactionBudget> getBudget, Action<TurnCompactionBudget> setBudget,
        Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync, Action<AgentTurnEvent> tryEmit, ILogger logger, CancellationToken invCt, IServiceProvider? services = null)
    {
        var call = context.CallContent;
        await emitAckAsync(new AgentTurnEvent.ToolStarted(call.CallId, call.Name, ToolJson.Serialize(call.Arguments)), invCt).ConfigureAwait(false);
        if (await CheckPreExecutionBlockAsync(context, call, effectivePlan, services, emitAckAsync, invCt).ConfigureAwait(false) is { } blocked) { return blocked; }
        var (result, serialized, fault) = await RootConsentElevation.ExecuteWithRootConsentAsync(
            context, call, effectivePlan, edge, sensitiveTelemetry, services, emitAckAsync, invCt).ConfigureAwait(false);
        if (fault is not null) { return await AgentToolCallMiddleware.HandleToolFaultAsync(fault, call, emitAckAsync, tryEmit, invCt).ConfigureAwait(false); }
        if (result is Dictionary<string, object?> { } earlyErr && earlyErr.ContainsKey("isError")) { return earlyErr; }

        ToolBelt.RecordUsed(effectivePlan.Conversation, call.Name);
        AgentToolCallMiddleware.WidenAfterToolCall(context, call, result, serialized, effectivePlan, activeResolved, activeDescriptor, initialOptions, knowledgeMessages, toolSurface, additionalTools, edge, setBudget, logger);
        var clipped = TurnCompactionFactory.ClipToolPayloadIfNeeded(serialized, getBudget().MaxToolResultChars);
        await emitAckAsync(new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, clipped), invCt).ConfigureAwait(false);
        return ReferenceEquals(clipped, serialized) ? result : clipped;
    }

    private static async Task<object?> CheckPreExecutionBlockAsync(
        FunctionInvocationContext context, FunctionCallContent call, TurnPlan effectivePlan,
        IServiceProvider? services, Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync, CancellationToken invCt)
    {
        if (context.Function is UnavailableToolFunction)
        {
            var payload = new Dictionary<string, object?> { ["isError"] = true, ["code"] = "tool_unavailable", ["tool"] = call.Name, ["message"] = "This tool is not available in this turn." };
            await emitAckAsync(new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, ToolJson.Serialize(payload)), invCt).ConfigureAwait(false);
            return payload;
        }
        if (effectivePlan.RequireApprovalForWrites
            && ToolApproval.RequiresTierTwoApproval(context.Function, context.Arguments, effectivePlan.Conversation)
            && !await ToolApproval.TryAuthorizeTierTwoAsync(services, effectivePlan.ScopeId, effectivePlan.Conversation, call, context.Arguments, invCt).ConfigureAwait(false))
        {
            var denied = new Dictionary<string, object?> { ["isError"] = true, ["code"] = "approval_denied", ["tool"] = call.Name, ["message"] = "Action was denied by the owner." };
            await emitAckAsync(new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, ToolJson.Serialize(denied)), invCt).ConfigureAwait(false);
            return denied;
        }
        return null;
    }

    private static async Task<(NeuronSurface? Restricted, IReadOnlyList<AIFunction> Meta, Type[] ContractTypes)> PopulateContractToolsAsync(
        NeuronSurface surface, Caller agentCaller, TurnPlan plan, EdgeAuthority? edge,
        List<AIFunction> routable, List<AIFunction> all, ILogger logger, CancellationToken ct)
    {
        Func<Type, bool> roomFilter = plan.TrustPosture == ThreadTrustPosture.CrossBrainShared
            ? static c => SharedRoomAgentPolicy.IsRoomSafeContract(c) && !NeuronContractDiscovery.IsAuthorityOrInternal(c)
            : static c => !NeuronContractDiscovery.IsAuthorityOrInternal(c);
        var roomFiltered = await surface.ForCallerAsync(agentCaller, roomFilter, ct).ConfigureAwait(false);
        IReadOnlyList<string> callable = [.. (await roomFiltered.Contracts(ct).ConfigureAwait(false)).Where(name => !NeuronContractDiscovery.IsAuthorityOrInternal(roomFiltered.FindContract(name)))];
        if (plan.RequestedContracts is { Length: > 0 } requested)
        {
            var wanted = requested.Select(surface.CurrentName).ToHashSet(StringComparer.Ordinal);
            callable = [.. callable.Where(wanted.Contains)];
        }
        if (callable.Count == 0) { return (null, [], []); }

        var restricted = roomFiltered.Restrict([.. callable]);
        var meta = AgentTools.Meta(edge, restricted, plan.Conversation);
        var contractTypes = callable.Select(surface.FindContract).Distinct().ToArray();
        routable.AddRange(AgentTools.For(edge, restricted, contractTypes, plan.Conversation, plan.MemoryScopeKey));
        if (plan.ToolSources is null) { routable.AddRange(await ToolSourceTools.For(restricted, contractTypes, edge, plan.Conversation, ct, logger).ConfigureAwait(false)); }
        all.AddRange(meta);
        all.AddRange(routable);
        return (restricted, meta, contractTypes);
    }

    private static async Task AppendExplicitAndOnlyToolsAsync(
        NeuronSurface? surface, TurnPlan plan, EdgeAuthority? edge,
        List<AIFunction> routable, List<AIFunction> all, ILogger logger, CancellationToken ct)
    {
        if (plan.ToolSources is { Length: > 0 } scopedKeys && surface is not null)
        {
            var scopedTools = await ToolSourceTools.ForKeys(surface, scopedKeys, edge, plan.Conversation, ct, logger).ConfigureAwait(false);
            routable.AddRange(scopedTools);
            all.AddRange(scopedTools);
        }
        if (plan.OnlyTools is { } onlyTools)
        {
            routable.AddRange(onlyTools);
            all.AddRange(onlyTools);
        }
    }

    private static async Task<(INeuronProxies? Proxies, IReadOnlyList<string> OpenApps)> AppendOperationToolsAsync(
        IServiceProvider services, TurnPlan plan, EdgeAuthority? edge, Func<string, CancellationToken, Task<IReadOnlyList<string>>> readOpenApps,
        List<AIFunction> routable, List<AIFunction> all, List<AIFunction> deferredOps, ILogger logger, CancellationToken ct)
    {
        if (!plan.IncludeComponentOperations || services.GetService<INeuronProxies>() is not { } proxies) { return (null, []); }
        var openApps = await readOpenApps(DigitalBrain.Brains.BrainKey.BrainOf(plan.Conversation), ct).ConfigureAwait(false);
        var allowedApps = ToolPolicy.AppsForAssistant(plan.AlwaysOnOperationApps, openApps, plan.OpenedOperationApps);
        var opTools = AgentTools.Operations(edge, proxies, plan.Conversation, allowedApps, logger);
        routable.AddRange(opTools);
        all.AddRange(opTools);
        var openNames = opTools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        deferredOps.AddRange(AgentTools.AllInstalledOperations(edge, proxies, plan.Conversation, logger).Where(op => openNames.Add(op.Name)));
        return (proxies, openApps);
    }

    private static void AddDynamicScreenTools(ActiveToolSurface toolSurface, EdgeAuthority? edge, string conversation)
    {
        if (toolSurface.Restricted is null || !Array.Exists(toolSurface.ContractTypes, static c => c == typeof(IDynamicScreen))) { return; }
        var existing = toolSurface.RoutableTools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var screenTool in AgentToolSet.CreateCoreScreenTools(toolSurface.Restricted, edge, conversation).Where(t => existing.Add(t.Name)))
        {
            toolSurface.RoutableTools.Add(screenTool);
            toolSurface.AllTools.Add(screenTool);
        }
    }
}
