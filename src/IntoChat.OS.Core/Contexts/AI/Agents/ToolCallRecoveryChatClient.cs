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
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (options?.Tools is not { Count: > 0 } tools) { return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false); }
        var opts = ClampSampling(options);
        var resp = await base.GetResponseAsync(messages, opts, cancellationToken).ConfigureAwait(false);
        var msg = resp.Messages.LastOrDefault(static m => m.Role == ChatRole.Assistant);
        if (msg is null || msg.Contents.OfType<FunctionCallContent>().Any() || string.IsNullOrWhiteSpace(msg.Text)) { return resp; }
        if (TryRecover(msg.Text, tools, out var calls, out var clean)) { Apply(msg, calls, clean); return resp; }
        if (!PseudoCallRx().IsMatch(msg.Text)) { return resp; }
        logger?.LogDebug("Local model emitted unmounted pseudo-call; retrying once with tool_unavailable feedback.");
        var retry = await base.GetResponseAsync([.. messages, msg, Feedback(tools)], opts, cancellationToken).ConfigureAwait(false);
        if (retry.Messages.LastOrDefault(static m => m.Role == ChatRole.Assistant) is { } rMsg && !rMsg.Contents.OfType<FunctionCallContent>().Any() && TryRecover(rMsg.Text, tools, out var rCalls, out var rClean)) { Apply(rMsg, rCalls, rClean); }
        return retry;
    }
    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (options?.Tools is not { Count: > 0 } tools) { await foreach (var u in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false)) { yield return u; } yield break; }
        var opts = ClampSampling(options);
        var buf = new List<ChatResponseUpdate>(); var sb = new StringBuilder(); bool buffering = false, hasCall = false;
        await foreach (var u in base.GetStreamingResponseAsync(messages, opts, cancellationToken).ConfigureAwait(false))
        {
            hasCall |= u.Contents.OfType<FunctionCallContent>().Any();
            if (!hasCall && !string.IsNullOrEmpty(u.Text)) { sb.Append(u.Text); buffering |= sb.ToString() is var s && (s.Contains("<tool_call", StringComparison.OrdinalIgnoreCase) || s.Contains("```", StringComparison.Ordinal)); }
            if (buffering && !hasCall) { buf.Add(u); } else { foreach (var b in buf) { yield return b; } buf.Clear(); yield return u; }
        }
        if (buf.Count == 0) { yield break; }
        var text = sb.ToString();
        if (!hasCall && TryRecover(text, tools, out var calls, out var clean)) { if (!string.IsNullOrWhiteSpace(clean)) { yield return new(ChatRole.Assistant, clean); } foreach (var c in calls) { yield return new(ChatRole.Assistant, [c]); } yield break; }
        if (!hasCall && PseudoCallRx().IsMatch(text)) { await foreach (var u in base.GetStreamingResponseAsync([.. messages, new(ChatRole.Assistant, text), Feedback(tools)], opts, cancellationToken).ConfigureAwait(false)) { yield return u; } yield break; }
        foreach (var b in buf) { yield return b; }
    }

    internal static ChatOptions ClampSampling(ChatOptions options) { var c = options.Clone(); c.Temperature = Math.Min(c.Temperature ?? 0.1f, 0.1f); c.TopP = Math.Min(c.TopP ?? 0.5f, 0.5f); return c; }
    private static ChatMessage Feedback(IList<AITool> tools) => new(ChatRole.User, $"[tool_unavailable] That tool is not mounted. Call only active tools via native tool calling ({string.Join(", ", tools.Select(static t => t.Name))}), or call tools_search. Never emit code blocks or XML.");
    private static void Apply(ChatMessage msg, List<FunctionCallContent> calls, string clean) { msg.Contents.Clear(); if (!string.IsNullOrWhiteSpace(clean)) { msg.Contents.Add(new TextContent(clean)); } foreach (var c in calls) { msg.Contents.Add(c); } }
    private static bool TryRecover(string text, IList<AITool> tools, out List<FunctionCallContent> calls, out string clean)
    {
        var allowed = tools.Select(static t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<FunctionCallContent>(); int i = 0;
        clean = JsonCallRx().Replace(text, m => { try { using var d = JsonDocument.Parse(m.Groups["j"].Value.Trim()); if (d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("name", out var n) && n.GetString() is { } name && allowed.Contains(name.Trim())) { var args = new Dictionary<string, object?>(StringComparer.Ordinal); if (d.RootElement.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object) { foreach (var p in a.EnumerateObject()) { args[p.Name] = p.Value.Clone(); } } list.Add(new($"rec_{++i}_{Guid.NewGuid():N}"[..20], name.Trim(), args)); return string.Empty; } } catch (JsonException) { } return m.Value; }).Trim();
        calls = list; return list.Count > 0;
    }
}
