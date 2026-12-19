using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.Mcp;

internal static class McpConfirmationGate
{
    public static async Task<ToolResult?> CheckAsync(
        McpToolConnectionState state,
        NeuronId id,
        Caller? caller,
        IConfirmationRequests? confirmations,
        string tool,
        Func<McpToolConnectionState, Task> saveState)
    {
        var mode = ResolveEffectiveMode(state, tool);
        if (mode == McpConfirmationMode.None) { return null; }
        if (caller is not null && caller.IsPersonInPerson(id.Brain) && caller.IsOwnerPresent) { return null; }
        var sessionKey = caller?.Conversation ?? caller?.Actor.ToString() ?? "default";
        if (await TryConsumePreapprovedAsync(state, mode, sessionKey, tool, saveState).ConfigureAwait(true)) { return null; }
        if (confirmations is null)
        {
            return new ToolResult(true, $"Confirmation is required before running '{tool}' on '{state.Title}', but confirmations are unavailable.", []);
        }
        if (await CheckExistingPendingAsync(state, confirmations, mode, sessionKey, tool, saveState).ConfigureAwait(true) is { } pendingResult)
        {
            return pendingResult.Allow ? null : pendingResult.Failure;
        }
        return await RequestNewConfirmationAsync(state, id, confirmations, mode, sessionKey, tool, saveState).ConfigureAwait(true);
    }

    public static McpToolConnectionState? ResolvePending(McpToolConnectionState state, ConfirmationResolved resolved)
    {
        var currentPending = state.PendingConfirmations ?? [];
        var pending = currentPending.FirstOrDefault(p => string.Equals(p.PlanId, resolved.PlanId, StringComparison.Ordinal));
        if (pending is null) { return null; }
        var remainingPending = currentPending.Where(p => !string.Equals(p.PlanId, resolved.PlanId, StringComparison.Ordinal)).ToArray();
        var approvedSessions = state.ApprovedSessions ?? [];
        var approvedSingleCalls = state.ApprovedSingleCalls ?? [];
        if (resolved is { Outcome: ConfirmationOutcome.Approved, Skipped: false, Approver.IsHuman: true })
        {
            (approvedSessions, approvedSingleCalls) = ApplyApproval(pending, approvedSessions, approvedSingleCalls);
        }
        return state with { PendingConfirmations = remainingPending, ApprovedSessions = approvedSessions, ApprovedSingleCalls = approvedSingleCalls };
    }

    private static McpConfirmationMode ResolveEffectiveMode(McpToolConnectionState state, string tool)
    {
        if (state.ConfirmationMode != McpConfirmationMode.Changes) { return state.ConfirmationMode; }
        var descriptor = state.Tools.FirstOrDefault(t => string.Equals(t.Name, tool.Trim(), StringComparison.OrdinalIgnoreCase));
        return descriptor is { ReadOnly: true } ? McpConfirmationMode.None : McpConfirmationMode.EveryCall;
    }

    private static async Task<bool> TryConsumePreapprovedAsync(
        McpToolConnectionState state, McpConfirmationMode mode, string sessionKey, string tool, Func<McpToolConnectionState, Task> saveState)
    {
        if (mode == McpConfirmationMode.OncePerSession && (state.ApprovedSessions ?? []).Contains(sessionKey, StringComparer.Ordinal)) { return true; }
        if (mode != McpConfirmationMode.EveryCall) { return false; }
        var singleCalls = state.ApprovedSingleCalls ?? [];
        var matchIndex = Array.FindIndex(singleCalls, c => string.Equals(c.SessionKey, sessionKey, StringComparison.Ordinal) && string.Equals(c.Tool, tool, StringComparison.Ordinal));
        if (matchIndex < 0) { return false; }
        await saveState(state with { ApprovedSingleCalls = singleCalls.Where((_, i) => i != matchIndex).ToArray() }).ConfigureAwait(true);
        return true;
    }

    private static async Task<(bool Allow, ToolResult? Failure)?> CheckExistingPendingAsync(
        McpToolConnectionState state, IConfirmationRequests confirmations, McpConfirmationMode mode, string sessionKey, string tool, Func<McpToolConnectionState, Task> saveState)
    {
        var matching = (state.PendingConfirmations ?? [])
            .Where(p => p.Mode == mode && string.Equals(p.SessionKey, sessionKey, StringComparison.Ordinal)
                && (mode == McpConfirmationMode.OncePerSession || string.Equals(p.Tool, tool, StringComparison.Ordinal)))
            .ToArray();
        foreach (var pending in matching)
        {
            var outcome = await confirmations.Outcome(pending.PlanId).ConfigureAwait(true);
            if (outcome is { Approved: true, Skipped: false, Approver.IsHuman: true })
            {
                await SaveApprovalAsync(state, pending.PlanId, mode, sessionKey, saveState).ConfigureAwait(true);
                return (true, null);
            }
            if (outcome is not null)
            {
                var remaining = (state.PendingConfirmations ?? []).Where(p => !string.Equals(p.PlanId, pending.PlanId, StringComparison.Ordinal)).ToArray();
                await saveState(state with { PendingConfirmations = remaining }).ConfigureAwait(true);
                continue;
            }
            return (false, PendingResult(pending.PlanId, tool, state.Title));
        }
        return null;
    }

    private static async Task<ToolResult?> RequestNewConfirmationAsync(
        McpToolConnectionState state, NeuronId id, IConfirmationRequests confirmations, McpConfirmationMode mode, string sessionKey, string tool, Func<McpToolConnectionState, Task> saveState)
    {
        var newPlanId = $"mcp:{id.Key}:{tool}:{Guid.NewGuid():N}";
        var result = await confirmations.Request(BuildPlan(newPlanId, id, state.Title, tool, mode)).ConfigureAwait(true);
        if (result is { Approved: true, Skipped: false, Approver.IsHuman: true })
        {
            if (mode == McpConfirmationMode.OncePerSession && !(state.ApprovedSessions ?? []).Contains(sessionKey, StringComparer.Ordinal))
            {
                await saveState(state with { ApprovedSessions = [.. state.ApprovedSessions ?? [], sessionKey] }).ConfigureAwait(true);
            }
            return null;
        }
        if (result is null)
        {
            await saveState(state with { PendingConfirmations = [.. state.PendingConfirmations ?? [], new McpPendingConfirmationEntry(newPlanId, sessionKey, tool, mode)] }).ConfigureAwait(true);
            return PendingResult(newPlanId, tool, state.Title);
        }
        return new ToolResult(true, $"Tool '{tool}' on '{state.Title}' was not approved ({result.Outcome}).", []);
    }

    private static async Task SaveApprovalAsync(
        McpToolConnectionState state, string planId, McpConfirmationMode mode, string sessionKey, Func<McpToolConnectionState, Task> saveState)
    {
        var remaining = (state.PendingConfirmations ?? []).Where(p => !string.Equals(p.PlanId, planId, StringComparison.Ordinal)).ToArray();
        var nextSessions = state.ApprovedSessions ?? [];
        if (mode == McpConfirmationMode.OncePerSession && !nextSessions.Contains(sessionKey, StringComparer.Ordinal)) { nextSessions = [.. nextSessions, sessionKey]; }
        await saveState(state with { PendingConfirmations = remaining, ApprovedSessions = nextSessions }).ConfigureAwait(true);
    }

    private static (string[] Sessions, McpApprovedSingleCall[] SingleCalls) ApplyApproval(
        McpPendingConfirmationEntry pending, string[] approvedSessions, McpApprovedSingleCall[] approvedSingleCalls)
    {
        if (pending.Mode == McpConfirmationMode.OncePerSession && !approvedSessions.Contains(pending.SessionKey, StringComparer.Ordinal))
        {
            return ([.. approvedSessions, pending.SessionKey], approvedSingleCalls);
        }
        if (pending.Mode == McpConfirmationMode.EveryCall && !approvedSingleCalls.Any(c => string.Equals(c.SessionKey, pending.SessionKey, StringComparison.Ordinal) && string.Equals(c.Tool, pending.Tool, StringComparison.Ordinal)))
        {
            return (approvedSessions, [.. approvedSingleCalls, new McpApprovedSingleCall(pending.SessionKey, pending.Tool)]);
        }
        return (approvedSessions, approvedSingleCalls);
    }

    private static ConfirmationPlan BuildPlan(string planId, NeuronId id, string title, string tool, McpConfirmationMode mode)
        => new(
            Id: planId, Action: ConfirmationAction.Other, Destructive: false,
            Title: $"Allow '{title}' tool '{tool}'?",
            Body: mode == McpConfirmationMode.OncePerSession ? $"Approve tool calls to MCP server '{title}' for this session." : $"Approve calling tool '{tool}' on MCP server '{title}'.",
            ApproveLabel: "Allow", DenyLabel: "Deny", TargetLabel: title)
        { RequiresPerson = true, Kind = "mcp.tool.run", Subject = $"{id.Key}/{tool}" };

    private static ToolResult PendingResult(string planId, string tool, string title)
        => new(true, $"Confirmation required ({planId}) before calling '{tool}' on '{title}'. Ask the user to approve confirmation '{planId}' and retry.", []);
}
