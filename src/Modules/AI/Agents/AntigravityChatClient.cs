using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.OS.Modules.Cli;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class AntigravityChatClient(
    IAntigravityAgent agent,
    string modelId,
    string? effort = null,
    string? workingDirectory = null) : IChatClient
{
    public const string DefaultModelId = "gemini-4-neon-low";
    private const int MaxToolSchemas = 32;
    private const int MaxContextChars = 16_000;

    private readonly IAntigravityAgent _agent = agent ?? throw new ArgumentNullException(nameof(agent));
    private readonly ChatClientMetadata _metadata = new("Antigravity", new Uri("cli://antigravity"), modelId);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var rawModel = string.IsNullOrWhiteSpace(options?.ModelId) ? modelId : options.ModelId;
        var model = EnforceModelPolicy(rawModel);
        var msgList = messages as IReadOnlyList<ChatMessage> ?? messages.ToArray();
        var prompt = BuildPromptEnvelope(msgList, options);
        var reply = await _agent.Ask(new AgentTurn(prompt, Model: model, Effort: effort ?? "low", WorkingDirectory: workingDirectory, TimeoutSeconds: 300), cancellationToken).ConfigureAwait(false);
        if (!reply.Succeeded)
        {
            var detail = string.IsNullOrWhiteSpace(reply.StandardError) ? reply.Text : reply.StandardError.Trim();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail) ? "Antigravity CLI exited with an error." : detail);
        }

        var assistantMessage = new ChatMessage(ChatRole.Assistant, reply.Text);
        if (options?.Tools is { Count: > 0 } tools)
        {
            if (ToolCallRecoveryParser.TryRecover(reply.Text, tools, static _ => { }, out var calls, out var clean))
            {
                ToolCallRecoveryParser.Apply(assistantMessage, calls, clean);
            }
            else if (ToolCallRecoveryParser.IsBareToolNameOrPseudoCall(reply.Text, tools))
            {
                var retryPrompt = BuildPromptEnvelope([.. msgList, assistantMessage, ToolCallRecoveryParser.Feedback(tools)], options);
                var retryReply = await _agent.Ask(new AgentTurn(retryPrompt, Model: model, Effort: effort ?? "low", WorkingDirectory: workingDirectory, TimeoutSeconds: 300), cancellationToken).ConfigureAwait(false);
                if (retryReply.Succeeded)
                {
                    reply = retryReply;
                    assistantMessage = new ChatMessage(ChatRole.Assistant, retryReply.Text);
                    if (ToolCallRecoveryParser.TryRecover(retryReply.Text, tools, static _ => { }, out var retryCalls, out var retryClean))
                    {
                        ToolCallRecoveryParser.Apply(assistantMessage, retryCalls, retryClean);
                    }
                }
            }
        }

        if (!assistantMessage.Contents.OfType<FunctionCallContent>().Any()
            && assistantMessage.Text.Contains("<tool_call", StringComparison.OrdinalIgnoreCase))
        {
            assistantMessage = new ChatMessage(ChatRole.Assistant, StripToolCallMarkup(assistantMessage.Text));
        }

        return new ChatResponse(assistantMessage)
        {
            ModelId = model,
            FinishReason = assistantMessage.Contents.OfType<FunctionCallContent>().Any()
                ? ChatFinishReason.ToolCalls
                : ChatFinishReason.Stop,
            Usage = reply.Usage is { } u
                ? new UsageDetails { InputTokenCount = u.InputTokens, OutputTokenCount = u.OutputTokens, TotalTokenCount = u.TotalTokens }
                : null,
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType == typeof(ChatClientMetadata) ? _metadata : null;

    public void Dispose() { }

    internal static string EnforceModelPolicy(string? requested)
    {
        var clean = string.IsNullOrWhiteSpace(requested) ? DefaultModelId : requested.Trim();
        if (clean.Contains("hydrogen", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Model '{clean}' is forbidden by IntoChat R4 model policy. Use '{DefaultModelId}' instead.");
        }

        return clean;
    }

    internal static string BuildPromptEnvelope(IReadOnlyList<ChatMessage> messages, ChatOptions? options)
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
        if (hasInstructions)
        {
            sb.AppendLine("[System & Resonance Context]");
            sb.AppendLine(Clip(options!.Instructions!, MaxContextChars / 2));
            sb.AppendLine();
        }

        foreach (var sys in messages.Where(static m => m.Role == ChatRole.System && !string.IsNullOrWhiteSpace(m.Text)))
        {
            sb.AppendLine("[Context]");
            sb.AppendLine(Clip(sys.Text!, 3_000));
            sb.AppendLine();
        }

        if (hasTools)
        {
            AppendToolsProtocol(sb, options!.Tools!);
        }

        AppendConversationTurns(sb, messages);
        return sb.ToString().Trim();
    }

    private static void AppendToolsProtocol(StringBuilder sb, IList<AITool> tools)
    {
        sb.AppendLine("[Available IntoChat OS & MCP Tools]");
        sb.AppendLine("When you need to invoke an OS/MCP tool, emit ONLY a `<tool_call>` block in this exact JSON format and wait for the result:");
        sb.AppendLine("<tool_call>{\"name\":\"<tool_name>\",\"arguments\":{...}}</tool_call>");
        foreach (var fn in tools.OfType<AIFunction>().Take(MaxToolSchemas))
        {
            sb.Append("- ").Append(fn.Name);
            if (!string.IsNullOrWhiteSpace(fn.Description))
            {
                sb.Append(": ").Append(Clip(fn.Description, 220));
            }

            sb.Append(" | schema: ").AppendLine(fn.JsonSchema.GetRawText());
        }

        sb.AppendLine();
    }

    private static void AppendConversationTurns(StringBuilder sb, IReadOnlyList<ChatMessage> messages)
    {
        var turns = messages.Where(static m => m.Role != ChatRole.System).TakeLast(10).ToArray();
        if (turns.Length > 1)
        {
            sb.AppendLine("[Conversation & Tool Trace]");
            for (var i = 0; i < turns.Length - 1; i++)
            {
                FormatTurn(sb, turns[i]);
            }

            sb.AppendLine();
        }

        if (turns.Length > 0)
        {
            var latest = turns[^1];
            if (latest.Role == ChatRole.User && !latest.Contents.OfType<FunctionResultContent>().Any())
            {
                sb.AppendLine("[User Request]");
                sb.AppendLine(latest.Text);
            }
            else
            {
                FormatTurn(sb, latest);
                sb.AppendLine("\nContinue based on the tool results above. Emit another `<tool_call>` if needed, or provide the final answer.");
            }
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
            sb.Append("[ToolResult ").Append(res.CallId).Append("]: ").AppendLine(Clip(res.Result?.ToString() ?? "null", 3_000));
        }

        if (!string.IsNullOrWhiteSpace(msg.Text))
        {
            sb.Append('[').Append(msg.Role.Value).Append("]: ").AppendLine(Clip(msg.Text, 3_000));
        }
    }

    private static string Clip(string value, int maxChars)
        => value.Length <= maxChars ? value : value[..maxChars] + "…";

    internal static string StripToolCallMarkup(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("<tool_call", StringComparison.OrdinalIgnoreCase)) { return text ?? string.Empty; }
        var pattern = "<tool_call\\b[^>]*>[\\s\\S]*?(?:</" + "tool_call>|$)";
        return System.Text.RegularExpressions.Regex.Replace(text, pattern, string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
    }
}
