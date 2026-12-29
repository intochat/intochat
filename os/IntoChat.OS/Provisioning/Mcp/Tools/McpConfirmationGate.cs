using System.Text.Json;
using IntoChat.Access;
using IntoChat.Confirmation;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Tools;

namespace IntoChat.Mcp;

internal static class McpConfirmationGate
{
    public static async Task<ToolResult?> CheckAsync(
        McpToolConnectionState state,
        NeuronId id,
        Caller? caller,
        IConfirmations? confirmations,
        string tool,
        Func<McpToolConnectionState, Task> saveState,
        CallerAuthority? edge = null,
        string? arguments = null)
    {
        var mode = ResolveEffectiveMode(state, tool, arguments);
        if (mode == McpConfirmationMode.None) { return null; }
        if (caller is not null && caller.IsPersonInPerson(id.Brain) && caller.IsOwnerPresent) { return null; }
        var sessionKey = caller?.Conversation ?? caller?.Actor.ToString() ?? "default";
        if (await TryConsumePreapprovedAsync(state, mode, sessionKey, tool, saveState).ConfigureAwait(true)) { return null; }
        if (confirmations is null)
        {
            return new ToolResult(true, $"Confirmation is required before running '{tool}' on '{state.Title}', but confirmations are unavailable.", []);
        }
        if (await CheckExistingPendingAsync(state, id, caller, edge, confirmations, mode, sessionKey, tool, saveState).ConfigureAwait(true) is { } pendingResult)
        {
            return pendingResult.Allow ? null : pendingResult.Failure;
        }
        return await RequestNewConfirmationAsync(state, id, caller, edge, confirmations, mode, sessionKey, tool, saveState).ConfigureAwait(true);
    }

    public static McpToolConnectionState? ResolvePending(McpToolConnectionState state, ConfirmationAnswered answered)
    {
        var currentPending = state.PendingConfirmations ?? [];
        var pending = currentPending.FirstOrDefault(p => string.Equals(p.PlanId, answered.Answer.Id, StringComparison.Ordinal));
        if (pending is null) { return null; }
        var remainingPending = currentPending.Where(p => !string.Equals(p.PlanId, answered.Answer.Id, StringComparison.Ordinal)).ToArray();
        var approvedSessions = state.ApprovedSessions ?? [];
        var approvedSingleCalls = state.ApprovedSingleCalls ?? [];
        if (answered.Answer.Approved)
        {
            (approvedSessions, approvedSingleCalls) = ApplyApproval(pending, approvedSessions, approvedSingleCalls);
        }
        return state with { PendingConfirmations = remainingPending, ApprovedSessions = approvedSessions, ApprovedSingleCalls = approvedSingleCalls };
    }

    private static readonly HashSet<string> CountPropertyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "limit", "maxResults", "pageSize", "top", "count", "batchSize", "records", "maxRecords",
    };

    private static McpConfirmationMode ResolveEffectiveMode(McpToolConnectionState state, string tool, string? arguments)
    {
        if (state.MaxRecordsWithoutConfirmation is { } ceiling && ExceedsRecordCeiling(arguments, ceiling))
        {
            return McpConfirmationMode.EveryCall;
        }

        if (state.ConfirmationMode != McpConfirmationMode.Changes) { return state.ConfirmationMode; }
        var descriptor = state.Tools.FirstOrDefault(t => string.Equals(t.Name, tool.Trim(), StringComparison.OrdinalIgnoreCase));
        return descriptor is { ReadOnly: true } ? McpConfirmationMode.None : McpConfirmationMode.EveryCall;
    }

    internal static bool ExceedsRecordCeiling(string? arguments, int ceiling)
    {
        if (string.IsNullOrWhiteSpace(arguments)) { return false; }
        try
        {
            using var doc = JsonDocument.Parse(arguments);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array) { return root.GetArrayLength() > ceiling; }
            if (root.ValueKind != JsonValueKind.Object) { return false; }

            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Array && prop.Value.GetArrayLength() > ceiling) { return true; }
                if (prop.Value.ValueKind == JsonValueKind.Number
                    && CountPropertyNames.Contains(prop.Name)
                    && prop.Value.TryGetInt32(out var count)
                    && count > ceiling)
                {
                    return true;
                }
            }
            return false;
        }
        catch (JsonException) { return false; }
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
        McpToolConnectionState state, NeuronId id, Caller? caller, CallerAuthority? edge, IConfirmations confirmations, McpConfirmationMode mode, string sessionKey, string tool, Func<McpToolConnectionState, Task> saveState)
    {
        var matching = (state.PendingConfirmations ?? [])
            .Where(p => p.Mode == mode && string.Equals(p.SessionKey, sessionKey, StringComparison.Ordinal)
                && (mode == McpConfirmationMode.OncePerSession || string.Equals(p.Tool, tool, StringComparison.Ordinal)))
            .ToArray();
        foreach (var pending in matching)
        {
            ConfirmationAnswer? outcome;
            using (EnterConfirmationScope(id.Brain, caller, edge))
            {
                outcome = await confirmations.Get(pending.PlanId).ConfigureAwait(true);
            }
            if (outcome is { Approved: true })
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
        McpToolConnectionState state, NeuronId id, Caller? caller, CallerAuthority? edge, IConfirmations confirmations, McpConfirmationMode mode, string sessionKey, string tool, Func<McpToolConnectionState, Task> saveState)
    {
        var newPlanId = $"mcp:{id.Key}:{tool}:{Guid.NewGuid():N}";
        using (EnterConfirmationScope(id.Brain, caller, edge))
        {
            await confirmations.Request(BuildPlan(newPlanId, id, state.Title, tool, mode)).ConfigureAwait(true);
        }
        await saveState(state with { PendingConfirmations = [.. state.PendingConfirmations ?? [], new McpPendingConfirmationEntry(newPlanId, sessionKey, tool, mode)] }).ConfigureAwait(true);
        return PendingResult(newPlanId, tool, state.Title);
    }

    private static IDisposable? EnterConfirmationScope(BrainId brain, Caller? caller, CallerAuthority? edge)
    {
        if (edge is null || (caller is not { Actor: Actor.Agent } && caller?.IsApp != true))
        {
            return null;
        }

        return edge.EnterKernel(brain);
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

    private static ConfirmationRequest BuildPlan(string planId, NeuronId id, string title, string tool, McpConfirmationMode mode)
        => new(
            planId,
            $"Allow '{title}' tool '{tool}'?",
            mode == McpConfirmationMode.OncePerSession ? $"Approve tool calls to MCP server '{title}' for this session." : $"Approve calling tool '{tool}' on MCP server '{title}'.",
            $"{id.Key}/{tool}",
            ApproveLabel: "Allow",
            DenyLabel: "Deny");

    private static ToolResult PendingResult(string planId, string tool, string title)
        => new(true, $"Confirmation required ({planId}) before calling '{tool}' on '{title}'. Ask the user to approve confirmation '{planId}' and retry.", []);
}
