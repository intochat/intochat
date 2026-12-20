using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class AntigravityPromptEnvelope
{
    private const int MaxToolSchemas = 32;
    private const int MaxInstructionsChars = 24_000;
    private const int MaxSystemBlockChars = 8_000;
    private const int MaxToolResultChars = 16_000;
    private const int MaxMessageTextChars = 12_000;

    public static void TrackSentTools(HashSet<string> sentTools, ChatOptions? options)
    {
        if (options?.Tools is not { Count: > 0 } tools) { return; }
        foreach (var fn in tools.OfType<AIFunction>().Take(MaxToolSchemas))
        {
            sentTools.Add(fn.Name);
        }
    }

    public static string Build(
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        bool isWarmContinuation,
        IReadOnlySet<string>? previouslySentTools)
    {
        var hasTools = options?.Tools is { Count: > 0 };
        var hasInstructions = !string.IsNullOrWhiteSpace(options?.Instructions);
        var hasToolResults = messages.Any(static m => m.Role == ChatRole.Tool || m.Contents.OfType<FunctionResultContent>().Any());
        var nonSystemCount = messages.Count(static m => m.Role != ChatRole.System);
        var hasSystemMessages = messages.Any(static m => m.Role == ChatRole.System && !string.IsNullOrWhiteSpace(m.Text));

        if (!hasTools && !hasInstructions && !hasSystemMessages && !hasToolResults && nonSystemCount <= 1)
        {
            var lastUser = messages.LastOrDefault(static m => m.Role == ChatRole.User)?.Text;
            if (!string.IsNullOrWhiteSpace(lastUser)) { return lastUser; }
        }

        var sb = new StringBuilder(2048);
        if (!isWarmContinuation)
        {
            if (hasInstructions)
            {
                sb.AppendLine("[System & Resonance Context]");
                sb.AppendLine(Clip(options!.Instructions!, MaxInstructionsChars));
                sb.AppendLine();
            }

            foreach (var sys in messages.Where(static m => m.Role == ChatRole.System && !string.IsNullOrWhiteSpace(m.Text)))
            {
                sb.AppendLine("[Context]");
                sb.AppendLine(Clip(sys.Text!, MaxSystemBlockChars));
                sb.AppendLine();
            }

            if (hasTools) { AppendToolsProtocol(sb, options!.Tools!, deltaOnly: false, previouslySentTools: null); }
            AppendConversationTurns(sb, messages, deltaOnly: false);
            return sb.ToString().Trim();
        }

        if (hasTools) { AppendToolsProtocol(sb, options!.Tools!, deltaOnly: true, previouslySentTools); }
        AppendConversationTurns(sb, messages, deltaOnly: true);
        return sb.ToString().Trim();
    }

    private static void AppendToolsProtocol(StringBuilder sb, IList<AITool> tools, bool deltaOnly, IReadOnlySet<string>? previouslySentTools)
    {
        var candidates = tools.OfType<AIFunction>().Take(MaxToolSchemas)
            .Where(fn => !deltaOnly || previouslySentTools is null || !previouslySentTools.Contains(fn.Name))
            .ToArray();
        if (candidates.Length == 0) { return; }

        sb.AppendLine(deltaOnly ? "[Newly Mounted IntoChat OS & MCP Tools]" : "[Available IntoChat OS & MCP Tools]");
        if (!deltaOnly)
        {
            sb.AppendLine("Do NOT use your host CLI file/shell tools (`view_file`, `run_command`, etc.); use ONLY the IntoChat `<tool_call>` JSON protocol below.");
            sb.AppendLine("When invoking OS/MCP tools, emit `<tool_call>` blocks (emit MULTIPLE `<tool_call>` blocks in the SAME reply whenever calls are independent, e.g. reading several files in parallel):");
            sb.AppendLine("<tool_call>{\"name\":\"<tool_name>\",\"arguments\":{...}}</tool_call>");
        }

        foreach (var fn in candidates)
        {
            sb.Append("- ").Append(fn.Name);
            if (!string.IsNullOrWhiteSpace(fn.Description)) { sb.Append(": ").Append(Clip(fn.Description, 220)); }
            sb.Append(" | schema: ").AppendLine(fn.JsonSchema.GetRawText());
        }

        sb.AppendLine();
    }

    private static void AppendConversationTurns(StringBuilder sb, IReadOnlyList<ChatMessage> messages, bool deltaOnly)
    {
        var turns = messages.Where(static m => m.Role != ChatRole.System).TakeLast(deltaOnly ? 2 : 24).ToArray();
        if (!deltaOnly && turns.Length > 1)
        {
            sb.AppendLine("[Conversation & Tool Trace]");
            for (var i = 0; i < turns.Length - 1; i++) { FormatTurn(sb, turns[i]); }
            sb.AppendLine();
        }

        if (turns.Length == 0) { return; }
        var latest = turns[^1];
        if (latest.Role == ChatRole.User && !latest.Contents.OfType<FunctionResultContent>().Any())
        {
            sb.AppendLine("[User Request]");
            sb.AppendLine(latest.Text);
        }
        else
        {
            FormatTurn(sb, latest);
            sb.AppendLine("\nContinue based on the tool results above. Batch independent `<tool_call>` blocks in one response when possible, or provide the final answer.");
        }
    }

    private static void FormatTurn(StringBuilder sb, ChatMessage msg)
    {
        foreach (var call in msg.Contents.OfType<FunctionCallContent>())
        {
            sb.Append("[Assistant ToolCall] ").Append(call.Name).AppendLine();
        }

        foreach (var res in msg.Contents.OfType<FunctionResultContent>())
        {
            sb.Append("[ToolResult ").Append(res.CallId).Append("]: ").AppendLine(Clip(SerializeToolResult(res.Result), MaxToolResultChars));
        }

        if (!string.IsNullOrWhiteSpace(msg.Text))
        {
            sb.Append('[').Append(msg.Role.Value).Append("]: ").AppendLine(Clip(msg.Text, MaxMessageTextChars));
        }
    }

    internal static string SerializeToolResult(object? value) => value switch
    {
        null => "null",
        string s => s,
        JsonElement el => el.ValueKind == JsonValueKind.String ? (el.GetString() ?? string.Empty) : el.GetRawText(),
        _ => ToolJson.Serialize(value),
    };

    private static string Clip(string value, int maxChars)
        => value.Length <= maxChars ? value : value[..maxChars] + "…";
}
