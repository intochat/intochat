using Microsoft.Extensions.AI;

namespace IntoChat.AI.Agents.Tools;

internal static class ToolApproval
{
    public static readonly TimeSpan SessionTrustTtl = TimeSpan.FromMinutes(30);

    public static readonly string[] ThreeApprovalOptions = ["Allow once", "Allow session", "Always allow"];

    public static AITool WithApprovalIfNeeded(AIFunction tool, bool readOnly, bool requireApprovalForWrites)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return requireApprovalForWrites && !readOnly ? new ApprovalRequiredAIFunction(tool) : tool;
    }

    public static IReadOnlyList<AITool> Apply(IEnumerable<AIFunction> tools, Func<AIFunction, bool> requiresApproval)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(requiresApproval);
        return tools.Select<AIFunction, AITool>(tool => requiresApproval(tool) ? new ApprovalRequiredAIFunction(tool) : tool).ToArray();
    }

    public static IReadOnlyList<ToolApprovalRequestContent> ExtractRequests(IEnumerable<AIContent> contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        return contents.OfType<ToolApprovalRequestContent>().ToArray();
    }

    public static ChatMessage CreateDecisionMessage(ToolApprovalRequestContent request, bool approved)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new ChatMessage(ChatRole.User, [request.CreateResponse(approved)]);
    }

    public static bool IsReadOnlyShellCommand(string? command)
        => ToolApprovalGuards.IsReadOnlyShellCommand(command);
}
