using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal static partial class ToolCallRecoveryParser
{
    [GeneratedRegex(@"<tool_call>\s*(?<j>[\s\S]*?)\s*</tool_call>|```(?:json|tool_call)\s*\r?\n(?<j>[\s\S]*?)\r?\n```", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex JsonCallRx();

    [GeneratedRegex(@"<tool_call\b|```(?:sh|bash|shell|text|txt|json|tool_call)?\s*\r?\n[\s\S]*?\r?\n```", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PseudoCallRx();

    [GeneratedRegex(@"<tool_call>[\s\S]*?</tool_call>|```(?:sh|bash|shell|text|txt|json|tool_call)?\s*\r?\n[\s\S]*?\r?\n```", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex StripPseudoCallRx();

    public static void ApplyRetryRecovery(ChatResponse retry, IList<AITool> tools, Action<Exception> logMalformed)
    {
        if (retry.Messages.LastOrDefault(static m => m.Role == ChatRole.Assistant) is not { } msg
            || msg.Contents.OfType<FunctionCallContent>().Any()
            || string.IsNullOrWhiteSpace(msg.Text))
        {
            return;
        }

        if (TryRecover(msg.Text, tools, logMalformed, out var rCalls, out var rClean)) { Apply(msg, rCalls, rClean); }
        else if (IsBareToolNameOrPseudoCall(msg.Text, tools)) { Apply(msg, [], StripPseudoCalls(msg.Text, tools)); }
    }

    public static bool TryBuildRecoveredUpdates(
        (List<ChatResponseUpdate> Updates, string Text, bool HasCall) attempt,
        IList<AITool> tools,
        Action<Exception> logMalformed,
        out IEnumerable<ChatResponseUpdate> updates)
    {
        if (attempt.HasCall) { updates = attempt.Updates; return true; }
        if (TryRecover(attempt.Text, tools, logMalformed, out var calls, out var clean)) { updates = ToRecoveredUpdates(calls, clean); return true; }
        if (!IsBareToolNameOrPseudoCall(attempt.Text, tools)) { updates = attempt.Updates; return true; }
        updates = [];
        return false;
    }

    public static IEnumerable<ChatResponseUpdate> ResolveSecondStreamingPass(
        (List<ChatResponseUpdate> Updates, string Text, bool HasCall) attempt,
        IList<AITool> tools,
        Action<Exception> logMalformed)
    {
        if (attempt.HasCall) { return attempt.Updates; }
        if (TryRecover(attempt.Text, tools, logMalformed, out var calls, out var clean)) { return ToRecoveredUpdates(calls, clean); }
        if (IsBareToolNameOrPseudoCall(attempt.Text, tools))
        {
            var stripped = StripPseudoCalls(attempt.Text, tools);
            return string.IsNullOrWhiteSpace(stripped) ? [] : [new ChatResponseUpdate(ChatRole.Assistant, stripped)];
        }

        return attempt.Updates;
    }

    public static ChatOptions ClampSampling(ChatOptions options)
    {
        var copy = options.Clone();
        copy.Temperature = Math.Min(copy.Temperature ?? 0.1f, 0.1f);
        copy.TopP = Math.Min(copy.TopP ?? 0.5f, 0.5f);
        return copy;
    }

    public static ChatMessage Feedback(IList<AITool> tools) => new(
        ChatRole.User,
        $"[tool_unavailable] Do not reply with a bare tool name, code block, or XML. Call one of the mounted tools directly using native tool calling ({string.Join(", ", tools.Select(static t => t.Name))}), or call tools_search.");

    public static bool IsBareToolNameOrPseudoCall(string text, IList<AITool> tools)
        => PseudoCallRx().IsMatch(text) || IsBareToolName(text, tools);

    public static void Apply(ChatMessage msg, List<FunctionCallContent> calls, string clean)
    {
        msg.Contents.Clear();
        if (!string.IsNullOrWhiteSpace(clean)) { msg.Contents.Add(new TextContent(clean)); }
        foreach (var call in calls) { msg.Contents.Add(call); }
    }

    public static bool TryRecover(string text, IList<AITool> tools, Action<Exception> logMalformed, out List<FunctionCallContent> calls, out string clean)
    {
        var allowed = tools.Select(static t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<FunctionCallContent>();
        var index = 0;
        clean = JsonCallRx().Replace(text, match => TryExtractRecoveredCall(match, allowed, list, ref index, logMalformed)).Trim();
        calls = list;
        return list.Count > 0;
    }

    private static IEnumerable<ChatResponseUpdate> ToRecoveredUpdates(List<FunctionCallContent> calls, string clean)
    {
        var stripped = StripPseudoCalls(clean);
        if (!string.IsNullOrWhiteSpace(stripped)) { yield return new(ChatRole.Assistant, stripped); }
        foreach (var call in calls) { yield return new(ChatRole.Assistant, [call]); }
    }

    private static string StripPseudoCalls(string text, IList<AITool>? tools = null)
    {
        var stripped = StripPseudoCallRx().Replace(text, string.Empty).Trim();
        return tools is not null && IsBareToolName(stripped, tools) ? string.Empty : stripped;
    }

    private static bool IsBareToolName(string text, IList<AITool> tools)
    {
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        var normalized = text.Trim().Trim('`', '"', '\'', ' ', '\t', '\r', '\n');
        if (normalized.EndsWith("()", StringComparison.Ordinal)) { normalized = normalized[..^2].Trim(); }
        if (normalized.EndsWith("({})", StringComparison.Ordinal)) { normalized = normalized[..^4].Trim(); }
        if (normalized.Length == 0 || normalized.Contains(' ', StringComparison.Ordinal)) { return false; }

        return string.Equals(normalized, "tools_search", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "neurons_search", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "screen_compose", StringComparison.OrdinalIgnoreCase)
            || tools.Any(tool => string.Equals(normalized, tool.Name, StringComparison.OrdinalIgnoreCase));
    }

    private static string TryExtractRecoveredCall(Match match, HashSet<string> allowed, List<FunctionCallContent> list, ref int index, Action<Exception> logMalformed)
    {
        try
        {
            using var doc = JsonDocument.Parse(match.Groups["j"].Value.Trim());
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("name", out var n)
                && n.GetString() is { } name
                && allowed.Contains(name.Trim()))
            {
                var args = ReadCallArguments(doc.RootElement);
                list.Add(new FunctionCallContent($"rec_{++index}_{Guid.NewGuid():N}"[..20], name.Trim(), args));
                return string.Empty;
            }
        }
        catch (JsonException ex) { logMalformed(ex); }

        return match.Value;
    }

    private static Dictionary<string, object?> ReadCallArguments(JsonElement root)
    {
        var args = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (root.TryGetProperty("arguments", out var argsEl) && argsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in argsEl.EnumerateObject()) { args[prop.Name] = prop.Value.Clone(); }
        }

        return args;
    }
}
