using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents.Tools;

/// <summary>
/// Standard <see cref="Microsoft.Extensions.AI"/> Human-in-the-Loop helpers for wrapping mutating tools
/// with <see cref="ApprovalRequiredAIFunction"/> and handling <see cref="ToolApprovalRequestContent"/> interrupts.
/// </summary>
internal static class ToolApproval
{
    /// <summary>Wraps <paramref name="tool"/> in <see cref="ApprovalRequiredAIFunction"/> when writes require approval.</summary>
    public static AITool WithApprovalIfNeeded(AIFunction tool, bool readOnly, bool requireApprovalForWrites)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return requireApprovalForWrites && !readOnly
            ? new ApprovalRequiredAIFunction(tool)
            : tool;
    }

    /// <summary>Wraps matching tools in <see cref="ApprovalRequiredAIFunction"/> according to <paramref name="requiresApproval"/>.</summary>
    public static IReadOnlyList<AITool> Apply(IEnumerable<AIFunction> tools, Func<AIFunction, bool> requiresApproval)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(requiresApproval);

        return tools
            .Select<AIFunction, AITool>(tool => requiresApproval(tool) ? new ApprovalRequiredAIFunction(tool) : tool)
            .ToArray();
    }

    /// <summary>Extracts any pending <see cref="ToolApprovalRequestContent"/> items from a streaming or turn response.</summary>
    public static IReadOnlyList<ToolApprovalRequestContent> ExtractRequests(IEnumerable<AIContent> contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        return contents.OfType<ToolApprovalRequestContent>().ToArray();
    }

    /// <summary>Creates the user-role resume message carrying the human's approval or rejection decision.</summary>
    public static ChatMessage CreateDecisionMessage(ToolApprovalRequestContent request, bool approved)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new ChatMessage(ChatRole.User, [request.CreateResponse(approved)]);
    }
}
