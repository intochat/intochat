using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal static class ReflexExecutionPipeline
{
    public sealed record ReflexExecutionOutcome(
        bool Succeeded,
        string ReplyText,
        List<(string ToolName, string ArgumentsJson, string ResultJson)> Traces);

    public static async Task<ReflexExecutionOutcome> TryExecuteAsync(
        IReadOnlyList<PlannedRuleCapabilityWire> plannedCalls,
        string? groundedReplyText,
        IServiceProvider? scopedServices,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        string conversationKey,
        string replyId,
        AgentDefinition? seated,
        Func<AgentTurnEvent, CancellationToken, Task>? onEventAsync,
        CancellationToken ct)
    {
        var stepOutputs = new List<Dictionary<string, string>>(plannedCalls.Count);
        var traces = new List<(string ToolName, string ArgumentsJson, string ResultJson)>(plannedCalls.Count);

        if (plannedCalls.Count > 0)
        {
            var availableTools = await ResolveAvailableToolsAsync(scopedServices, edge, capturedCaller, conversationKey, seated, ct).ConfigureAwait(false);
            if (availableTools is null || plannedCalls.Any(p => ResolveTool(availableTools, p.ToolOrContractName) is null))
            { return new ReflexExecutionOutcome(false, string.Empty, traces); }
            if (!await ExecutePlannedCallsAsync(plannedCalls, availableTools, stepOutputs, traces, edge, capturedCaller, replyId, onEventAsync, ct).ConfigureAwait(false))
            { return new ReflexExecutionOutcome(false, string.Empty, traces); }
        }
        var rawReply = string.IsNullOrWhiteSpace(groundedReplyText) ? "Done." : groundedReplyText;
        return new ReflexExecutionOutcome(true, BrainResonanceCoordinator.ResolveStepDataflowPlaceholders(rawReply, stepOutputs, escapeForJson: false), traces);
    }

    private static async Task<Dictionary<string, ContractTool>?> ResolveAvailableToolsAsync(
        IServiceProvider? scopedServices, EdgeAuthority? edge, Caller? capturedCaller, string conversationKey, AgentDefinition? seated, CancellationToken ct)
    {
        var surface = scopedServices?.GetService<NeuronSurface>();
        using var callerScope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
        if (surface is null || !surface.CanObserve || AgentTools.AgentCaller(edge, conversationKey) is not { } agentCaller)
        {
            return null;
        }

        var callableSurface = await surface.ForCallerAsync(agentCaller, ct).ConfigureAwait(false);
        var composed = await callableSurface.Contracts(ct).ConfigureAwait(false);
        if (composed.Count == 0) { return null; }

        var restricted = callableSurface.Restrict(composed);
        Type[] contractTypes = [.. composed.Select(callableSurface.FindContract).Distinct()];
        var memoryScopeKey = seated?.MemoryScopeKey ?? "memory/bots/ino";
        return AgentTools.For(edge, restricted, contractTypes, conversationKey, memoryScopeKey).ToDictionary(static t => t.Name, StringComparer.Ordinal);
    }

    private static async Task<bool> ExecutePlannedCallsAsync(
        IReadOnlyList<PlannedRuleCapabilityWire> plannedCalls,
        Dictionary<string, ContractTool> availableTools,
        List<Dictionary<string, string>> stepOutputs,
        List<(string ToolName, string ArgumentsJson, string ResultJson)> traces,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        string replyId,
        Func<AgentTurnEvent, CancellationToken, Task>? onEventAsync,
        CancellationToken ct)
    {
        var idx = 0;
        foreach (var planned in plannedCalls)
        {
            idx++;
            var callId = $"gi-s1-{replyId}-{idx}";
            var tool = ResolveTool(availableTools, planned.ToolOrContractName) ?? throw new KeyNotFoundException($"Unknown System-1 tool '{planned.ToolOrContractName}'.");
            if (!await ExecuteSinglePlannedCallAsync(planned, tool, callId, stepOutputs, traces, edge, capturedCaller, onEventAsync, ct).ConfigureAwait(false))
            {
                return false;
            }
        }
        return true;
    }

    private static async Task<bool> ExecuteSinglePlannedCallAsync(
        PlannedRuleCapabilityWire planned, ContractTool tool, string callId, List<Dictionary<string, string>> stepOutputs,
        List<(string ToolName, string ArgumentsJson, string ResultJson)> traces, EdgeAuthority? edge, Caller? capturedCaller,
        Func<AgentTurnEvent, CancellationToken, Task>? onEventAsync, CancellationToken ct)
    {
        var argsJson = BrainResonanceCoordinator.ResolveStepDataflowPlaceholders(planned.ArgumentsJson, stepOutputs, escapeForJson: true);
        if (onEventAsync is not null) { await onEventAsync(new AgentTurnEvent.ToolStarted(callId, tool.Name, argsJson), ct).ConfigureAwait(false); }
        try
        {
            object? toolRes;
            using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null) { toolRes = await tool.InvokeAsync(ParseFlatArgs(argsJson), ct).ConfigureAwait(false); }
            var serialized = ToolJson.Serialize(toolRes);
            stepOutputs.Add(BrainResonanceCoordinator.ExtractFlatJsonResultFields(serialized));
            traces.Add((tool.Name, argsJson, serialized));
            if (onEventAsync is not null) { await onEventAsync(new AgentTurnEvent.ToolCompleted(callId, tool.Name, serialized), ct).ConfigureAwait(false); }
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (onEventAsync is not null) { await onEventAsync(new AgentTurnEvent.ToolFailed(callId, tool.Name, "tool_failed", ex.Message), ct).ConfigureAwait(false); }
            return false;
        }
    }

    private static AIFunctionArguments ParseFlatArgs(string argsJson)
    {
        var args = new AIFunctionArguments();
        if (string.IsNullOrWhiteSpace(argsJson)) { return args; }
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return args; }
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                args[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number when prop.Value.TryGetInt64(out var l) => l,
                    JsonValueKind.Number when prop.Value.TryGetDouble(out var d) => d,
                    _ => prop.Value.Clone(),
                };
            }
        }
        catch (JsonException)
        {
            return args;
        }

        return args;
    }

    internal static bool IsSafeSystemOneProbeTool(string toolName)
        => toolName is "os_shell_which" or "os_which" or "fs_glob" or "fs_read" or "fs_grep" or "windows_roots" or "windows_facts";

    private static ContractTool? ResolveTool(Dictionary<string, ContractTool> availableTools, string toolName)
    {
        if (availableTools.TryGetValue(toolName, out var exact)) { return exact; }
        if (string.Equals(toolName, "os_which", StringComparison.OrdinalIgnoreCase)
            && availableTools.TryGetValue("os_shell_which", out var aliased))
        {
            return aliased;
        }

        return null;
    }
}
