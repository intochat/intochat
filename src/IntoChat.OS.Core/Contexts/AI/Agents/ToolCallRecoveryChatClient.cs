using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed partial class ToolCallRecoveryChatClient(IChatClient inner, ILogger? logger = null) : DelegatingChatClient(inner)
{
    [GeneratedRegex(@"<tool_call>\s*(?<j>[\s\S]*?)\s*</tool_call>|```(?:json|tool_call)\s*\r?\n(?<j>[\s\S]*?)\r?\n```", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex JsonCallRx();
    [GeneratedRegex(@"<tool_call\b|```(?:sh|bash|shell|text|txt|json|tool_call)?\s*\r?\n[\s\S]*?\r?\n```", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PseudoCallRx();
    [GeneratedRegex(@"<tool_call>[\s\S]*?</tool_call>|```(?:sh|bash|shell|text|txt|json|tool_call)?\s*\r?\n[\s\S]*?\r?\n```", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex StripPseudoCallRx();

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (options?.Tools is not { Count: > 0 } tools) { return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false); }
        var opts = ClampSampling(options);
        var resp = await base.GetResponseAsync(messages, opts, cancellationToken).ConfigureAwait(false);
        var msg = resp.Messages.LastOrDefault(static m => m.Role == ChatRole.Assistant);
        if (msg is null || msg.Contents.OfType<FunctionCallContent>().Any() || string.IsNullOrWhiteSpace(msg.Text)) { return resp; }
        if (TryRecover(msg.Text, tools, out var calls, out var clean)) { Apply(msg, calls, clean); return resp; }
        if (!IsBareToolNameOrPseudoCall(msg.Text, tools)) { return resp; }
        logger?.LogDebug("Local model emitted unmounted pseudo-call or bare tool name; retrying once with tool_unavailable feedback.");
        var retry = await base.GetResponseAsync([.. messages, msg, Feedback(tools)], opts, cancellationToken).ConfigureAwait(false);
        if (retry.Messages.LastOrDefault(static m => m.Role == ChatRole.Assistant) is { } rMsg && !rMsg.Contents.OfType<FunctionCallContent>().Any() && !string.IsNullOrWhiteSpace(rMsg.Text))
        {
            if (TryRecover(rMsg.Text, tools, out var rCalls, out var rClean)) { Apply(rMsg, rCalls, rClean); }
            else if (IsBareToolNameOrPseudoCall(rMsg.Text, tools)) { Apply(rMsg, [], StripPseudoCalls(rMsg.Text, tools)); }
        }
        return retry;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (options?.Tools is not { Count: > 0 } tools)
        {
            await foreach (var u in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false)) { yield return u; }
            yield break;
        }

        var opts = ClampSampling(options);
        var attempt1 = await BufferStreamingPassAsync(messages, opts, cancellationToken).ConfigureAwait(false);
        if (attempt1.HasCall)
        {
            foreach (var u in attempt1.Updates) { yield return u; }
            yield break;
        }

        if (TryRecover(attempt1.Text, tools, out var calls, out var clean))
        {
            foreach (var u in ToRecoveredUpdates(calls, clean)) { yield return u; }
            yield break;
        }

        if (IsBareToolNameOrPseudoCall(attempt1.Text, tools))
        {
            logger?.LogDebug("Local model emitted unmounted pseudo-call or bare tool name in stream; retrying once with tool_unavailable feedback.");
            var attempt2 = await BufferStreamingPassAsync([.. messages, new(ChatRole.Assistant, attempt1.Text), Feedback(tools)], opts, cancellationToken).ConfigureAwait(false);
            if (attempt2.HasCall)
            {
                foreach (var u in attempt2.Updates) { yield return u; }
                yield break;
            }

            if (TryRecover(attempt2.Text, tools, out var rCalls, out var rClean))
            {
                foreach (var u in ToRecoveredUpdates(rCalls, rClean)) { yield return u; }
                yield break;
            }

            if (IsBareToolNameOrPseudoCall(attempt2.Text, tools))
            {
                var stripped = StripPseudoCalls(attempt2.Text, tools);
                if (!string.IsNullOrWhiteSpace(stripped)) { yield return new(ChatRole.Assistant, stripped); }
                yield break;
            }

            foreach (var u in attempt2.Updates) { yield return u; }
            yield break;
        }

        foreach (var u in attempt1.Updates) { yield return u; }
    }

    private async Task<(List<ChatResponseUpdate> Updates, string Text, bool HasCall)> BufferStreamingPassAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions opts,
        CancellationToken cancellationToken)
    {
        var updates = new List<ChatResponseUpdate>();
        var sb = new StringBuilder();
        var hasCall = false;
        await foreach (var u in base.GetStreamingResponseAsync(messages, opts, cancellationToken).ConfigureAwait(false))
        {
            hasCall |= u.Contents.OfType<FunctionCallContent>().Any();
            if (!string.IsNullOrEmpty(u.Text)) { sb.Append(u.Text); }
            updates.Add(u);
        }

        return (updates, sb.ToString(), hasCall);
    }

    private static IEnumerable<ChatResponseUpdate> ToRecoveredUpdates(List<FunctionCallContent> calls, string clean)
    {
        var stripped = StripPseudoCalls(clean);
        if (!string.IsNullOrWhiteSpace(stripped)) { yield return new(ChatRole.Assistant, stripped); }
        foreach (var c in calls) { yield return new(ChatRole.Assistant, [c]); }
    }

    private static string StripPseudoCalls(string text, IList<AITool>? tools = null)
    {
        var stripped = StripPseudoCallRx().Replace(text, string.Empty).Trim();
        return tools is not null && IsBareToolName(stripped, tools) ? string.Empty : stripped;
    }

    internal static bool IsBareToolNameOrPseudoCall(string text, IList<AITool> tools)
        => PseudoCallRx().IsMatch(text) || IsBareToolName(text, tools);

    private static bool IsBareToolName(string text, IList<AITool> tools)
    {
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        var normalized = text.Trim().Trim('`', '"', '\'', ' ', '\t', '\r', '\n');
        if (normalized.EndsWith("()", StringComparison.Ordinal)) { normalized = normalized[..^2].Trim(); }
        if (normalized.EndsWith("({})", StringComparison.Ordinal)) { normalized = normalized[..^4].Trim(); }
        if (normalized.Length == 0 || normalized.Contains(' ', StringComparison.Ordinal)) { return false; }
        if (string.Equals(normalized, "tools_search", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "neurons_search", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "screen_compose", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var tool in tools)
        {
            if (string.Equals(normalized, tool.Name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static ChatOptions ClampSampling(ChatOptions options) { var c = options.Clone(); c.Temperature = Math.Min(c.Temperature ?? 0.1f, 0.1f); c.TopP = Math.Min(c.TopP ?? 0.5f, 0.5f); return c; }
    private static ChatMessage Feedback(IList<AITool> tools) => new(ChatRole.User, $"[tool_unavailable] Do not reply with a bare tool name, code block, or XML. Call one of the mounted tools directly using native tool calling ({string.Join(", ", tools.Select(static t => t.Name))}), or call tools_search.");
    private static void Apply(ChatMessage msg, List<FunctionCallContent> calls, string clean) { msg.Contents.Clear(); if (!string.IsNullOrWhiteSpace(clean)) { msg.Contents.Add(new TextContent(clean)); } foreach (var c in calls) { msg.Contents.Add(c); } }
    private static bool TryRecover(string text, IList<AITool> tools, out List<FunctionCallContent> calls, out string clean)
    {
        var allowed = tools.Select(static t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<FunctionCallContent>(); int i = 0;
        clean = JsonCallRx().Replace(text, m => { try { using var d = JsonDocument.Parse(m.Groups["j"].Value.Trim()); if (d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("name", out var n) && n.GetString() is { } name && allowed.Contains(name.Trim())) { var args = new Dictionary<string, object?>(StringComparer.Ordinal); if (d.RootElement.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object) { foreach (var p in a.EnumerateObject()) { args[p.Name] = p.Value.Clone(); } } list.Add(new($"rec_{++i}_{Guid.NewGuid():N}"[..20], name.Trim(), args)); return string.Empty; } } catch (JsonException) { } return m.Value; }).Trim();
        calls = list; return list.Count > 0;
    }
}
