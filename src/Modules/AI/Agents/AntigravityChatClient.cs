using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.Cli;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class AntigravityChatClient(
    IAntigravityAgent agent,
    string modelId,
    string? effort = null,
    string? workingDirectory = null,
    IAntigravityStreamPool? streamPool = null) : IChatClient
{
    public const string DefaultModelId = "gemini-4-neon-low";

    private readonly IAntigravityAgent _agent = agent ?? throw new ArgumentNullException(nameof(agent));
    private readonly ChatClientMetadata _metadata = new("Antigravity", new Uri("cli://antigravity"), modelId);
    private readonly HashSet<string> _sentToolNames = new(StringComparer.Ordinal);
    private string? _warmConversationId;
    private bool _sentBaseContext;

    private bool _hydratedFromGrain;

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureHydratedSessionIdAsync(options, cancellationToken).ConfigureAwait(false);
        var rawModel = string.IsNullOrWhiteSpace(options?.ModelId) ? modelId : options.ModelId;
        var model = EnforceModelPolicy(rawModel);
        var msgList = messages as IReadOnlyList<ChatMessage> ?? messages.ToArray();
        var isWarmContinuation = !string.IsNullOrWhiteSpace(_warmConversationId) && _sentBaseContext;
        var prompt = BuildStatefulEnvelope(msgList, options, isWarmContinuation);

        var reply = await AskCoreAsync(new AgentTurn(prompt, Model: model, Effort: effort ?? "low", WorkingDirectory: workingDirectory, TimeoutSeconds: 300), cancellationToken).ConfigureAwait(false);
        if (!reply.Succeeded)
        {
            var detail = string.IsNullOrWhiteSpace(reply.StandardError) ? reply.Text : reply.StandardError.Trim();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail) ? "Antigravity CLI exited with an error." : detail);
        }

        RecordWarmSessionState(reply.ConversationId, options);
        var assistantMessage = new ChatMessage(ChatRole.Assistant, reply.Text);
        if (options?.Tools is { Count: > 0 } tools)
        {
            if (ToolCallRecoveryParser.TryRecover(reply.Text, tools, static _ => { }, out var calls, out var clean))
            {
                ToolCallRecoveryParser.Apply(assistantMessage, calls, clean);
            }
            else if (ToolCallRecoveryParser.IsBareToolNameOrPseudoCall(reply.Text, tools))
            {
                var retryPrompt = BuildStatefulEnvelope([.. msgList, assistantMessage, ToolCallRecoveryParser.Feedback(tools)], options, isWarmContinuation: !string.IsNullOrWhiteSpace(_warmConversationId));
                var retryReply = await AskCoreAsync(new AgentTurn(retryPrompt, Model: model, Effort: effort ?? "low", WorkingDirectory: workingDirectory, TimeoutSeconds: 300), cancellationToken).ConfigureAwait(false);
                if (retryReply.Succeeded)
                {
                    reply = retryReply;
                    RecordWarmSessionState(retryReply.ConversationId, options);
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
        var hasTools = options?.Tools is { Count: > 0 };
        if (streamPool is null || hasTools)
        {
            var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            foreach (var update in response.ToChatResponseUpdates()) { yield return update; }
            yield break;
        }

        await EnsureHydratedSessionIdAsync(options, cancellationToken).ConfigureAwait(false);
        var rawModel = string.IsNullOrWhiteSpace(options?.ModelId) ? modelId : options.ModelId;
        var model = EnforceModelPolicy(rawModel);
        var msgList = messages as IReadOnlyList<ChatMessage> ?? messages.ToArray();
        var prompt = BuildStatefulEnvelope(msgList, options, !string.IsNullOrWhiteSpace(_warmConversationId) && _sentBaseContext);
        var turn = new AgentTurn(prompt, Model: model, Effort: effort ?? "low", WorkingDirectory: workingDirectory, TimeoutSeconds: 300);

        await foreach (var chunk in streamPool.StreamTurnAsync(turn, _warmConversationId, cancellationToken).ConfigureAwait(false))
        {
            if (!string.IsNullOrEmpty(chunk.TextDelta))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk.TextDelta) { ModelId = model };
            }

            if (chunk.FinalReply is { } final)
            {
                if (!final.Succeeded)
                {
                    var detail = string.IsNullOrWhiteSpace(final.StandardError) ? final.Text : final.StandardError.Trim();
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail) ? "Antigravity CLI exited with an error." : detail);
                }

                RecordWarmSessionState(final.ConversationId, options);
                if (final.Usage is { } u)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = u.InputTokens, OutputTokenCount = u.OutputTokens, TotalTokenCount = u.TotalTokens })])
                    {
                        ModelId = model,
                        FinishReason = ChatFinishReason.Stop,
                    };
                }
            }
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
        => AntigravityPromptEnvelope.Build(messages, options, isWarmContinuation: false, previouslySentTools: null);

    internal static string StripToolCallMarkup(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("<tool_call", StringComparison.OrdinalIgnoreCase)) { return text ?? string.Empty; }
        var pattern = "<tool_call\\b[^>]*>[\\s\\S]*?(?:</" + "tool_call>|$)";
        return System.Text.RegularExpressions.Regex.Replace(text, pattern, string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
    }

    private async Task EnsureHydratedSessionIdAsync(ChatOptions? options, CancellationToken ct)
    {
        if (_hydratedFromGrain) { return; }
        _hydratedFromGrain = true;
        if (!string.IsNullOrWhiteSpace(_warmConversationId)) { return; }
        var persisted = await _agent.CurrentConversationId(ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(persisted))
        {
            _warmConversationId = persisted;
            _sentBaseContext = true;
            AntigravityPromptEnvelope.TrackSentTools(_sentToolNames, options);
        }
    }

    private Task<AgentReply> AskCoreAsync(AgentTurn turn, CancellationToken ct)
        => streamPool is not null && !string.IsNullOrWhiteSpace(_warmConversationId)
            ? streamPool.RunTurnAsync(turn, _warmConversationId, onDelta: null, ct)
            : _agent.Ask(turn, ct);

    private void RecordWarmSessionState(string? conversationId, ChatOptions? options)
    {
        if (string.IsNullOrWhiteSpace(conversationId)) { return; }
        _warmConversationId = conversationId;
        _sentBaseContext = true;
        AntigravityPromptEnvelope.TrackSentTools(_sentToolNames, options);
    }

    private string BuildStatefulEnvelope(IReadOnlyList<ChatMessage> messages, ChatOptions? options, bool isWarmContinuation)
        => AntigravityPromptEnvelope.Build(messages, options, isWarmContinuation, isWarmContinuation ? _sentToolNames : null);
}
