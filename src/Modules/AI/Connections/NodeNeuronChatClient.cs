using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Connections;

internal sealed class NodeNeuronChatClient(
    IInferenceConnection connection,
    BrainId brain,
    string modelId,
    EdgeAuthority? edge) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var req = BuildTurnRequest(messages, modelId, options);
        using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;
        var reply = await connection.CompleteChat(req, cancellationToken).ConfigureAwait(false);

        var contents = new List<AIContent>();
        if (!string.IsNullOrEmpty(reply.Text)) { contents.Add(new TextContent(reply.Text)); }
        AddToolCalls(contents, reply.ToolCalls);

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
        {
            ModelId = modelId,
            Usage = reply.InputTokens is not null || reply.OutputTokens is not null
                ? new UsageDetails { InputTokenCount = reply.InputTokens, OutputTokenCount = reply.OutputTokens }
                : null,
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var req = BuildTurnRequest(messages, modelId, options);
        using var _ = edge is { Current: null } ? edge.Enter(edge.Module(AIModule.ModuleName, brain)) : null;

        await foreach (var delta in connection.StreamChat(req, cancellationToken).ConfigureAwait(false))
        {
            var contents = new List<AIContent>();
            if (!string.IsNullOrEmpty(delta.TextDelta)) { contents.Add(new TextContent(delta.TextDelta)); }
            if (delta.ToolCalls is { Length: > 0 } calls) { AddToolCalls(contents, calls); }
            if (delta.InputTokens is not null || delta.OutputTokens is not null)
            {
                contents.Add(new UsageContent(new UsageDetails { InputTokenCount = delta.InputTokens, OutputTokenCount = delta.OutputTokens }));
            }
            if (contents.Count > 0)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, contents) { ModelId = modelId };
            }
        }
    }

    private static void AddToolCalls(List<AIContent> contents, InferenceChatToolCall[] calls)
    {
        foreach (var tc in calls)
        {
            contents.Add(new FunctionCallContent(tc.CallId, tc.Name, TryDeserializeArgs(tc.ArgumentsJson)));
        }
    }

    private static Dictionary<string, object?>? TryDeserializeArgs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) { return null; }
        try { return AiToolArgumentsJson.DeserializeObjectMap(json); }
        catch (JsonException) { return null; }
    }

    private static InferenceChatRequest BuildTurnRequest(IEnumerable<ChatMessage> messages, string fallbackModelId, ChatOptions? options)
    {
        var turnMessages = new List<InferenceChatTurnMessage>();
        foreach (var msg in messages)
        {
            AppendTurnMessages(turnMessages, msg);
        }

        InferenceChatToolSpec[]? toolSpecs = options?.Tools is { Count: > 0 } tools
            ? tools.OfType<AIFunctionDeclaration>().Select(static f => new InferenceChatToolSpec(f.Name, f.Description, f.JsonSchema.GetRawText())).ToArray()
            : null;
        return new InferenceChatRequest(options?.ModelId ?? fallbackModelId, [.. turnMessages], toolSpecs, options?.MaxOutputTokens, options?.Temperature);
    }

    private static void AppendTurnMessages(List<InferenceChatTurnMessage> target, ChatMessage msg)
    {
        var fcs = msg.Contents.OfType<FunctionCallContent>().ToArray();
        var frs = msg.Contents.OfType<FunctionResultContent>().ToArray();
        if (fcs.Length > 0)
        {
            foreach (var fc in fcs)
            {
                target.Add(new InferenceChatTurnMessage("assistant", msg.Text ?? string.Empty, fc.CallId, fc.Name, fc.Arguments is null ? "{}" : AiToolArgumentsJson.SerializeObjectMap(fc.Arguments)));
            }
            return;
        }

        if (frs.Length > 0)
        {
            foreach (var fr in frs)
            {
                target.Add(new InferenceChatTurnMessage("tool", fr.Result?.ToString() ?? string.Empty, fr.CallId));
            }
            return;
        }

        target.Add(new InferenceChatTurnMessage(msg.Role.Value, msg.Text ?? string.Empty));
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }
}
