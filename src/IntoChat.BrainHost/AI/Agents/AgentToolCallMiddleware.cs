using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Agents;

internal static class AgentToolCallMiddleware
{
    public static ValueTask<object?> InvokeToolWithConcurrencyPolicyAsync(
        FunctionInvocationContext context,
        TurnSession session,
        CancellationToken invCt)
        => session.ExecuteWithConcurrencyPolicyAsync(
            IsConcurrentReadOnlyTool(context.Function),
            ct => AgentTurnToolInvoker.InvokeToolAsync(context, session, ct),
            invCt);

    internal static bool IsConcurrentReadOnlyTool(AIFunction function)
    {
        if (function is ContractTool ct && ct.Schema.ReadOnly) { return true; }
        if (function.AdditionalProperties.TryGetValue("readOnly", out var ro) && ro is true) { return true; }
        var name = function.Name;
        return name is "fs_read" or "fs_glob" or "fs_grep" or "os_shell_which" or "files_find" or "files_open"
            || name.EndsWith("_read_file", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_read", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_list", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_list_worktrees", StringComparison.OrdinalIgnoreCase)
            || name.Contains("search_memory", StringComparison.OrdinalIgnoreCase)
            || name.Contains("read_memory", StringComparison.OrdinalIgnoreCase);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Captures tool invocation fault into ExceptionDispatchInfo for HandleToolFaultAsync.")]
    public static async Task<(object? Result, string Serialized, ExceptionDispatchInfo? Fault)> ExecuteToolCallAsync(
        FunctionInvocationContext context, FunctionCallContent call, bool sensitiveTelemetry, CancellationToken invCt)
    {
        using var toolSpan = AgentTelemetry.Tool(call, sensitiveTelemetry, (context.Function as ContractTool)?.Schema);
        try
        {
            var result = await context.Function.InvokeAsync(context.Arguments, invCt).ConfigureAwait(false);
            invCt.ThrowIfCancellationRequested();
            var serialized = ToolJson.Serialize(result);
            AgentTelemetry.Result(toolSpan, serialized, sensitiveTelemetry);
            return (result, serialized, null);
        }
        catch (Exception error)
        {
            AgentTelemetry.Failed(toolSpan, error);
            return (null, string.Empty, ExceptionDispatchInfo.Capture(error));
        }
    }

    public static async Task<object?> HandleToolFaultAsync(
        ExceptionDispatchInfo fault,
        FunctionCallContent call,
        Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync,
        Action<AgentTurnEvent> tryEmit,
        CancellationToken invCt)
    {
        var src = fault.SourceException;
        if (src is ConfinementDenied)
        {
            var denied = new Dictionary<string, object?> { ["isError"] = true, ["code"] = "confinement_denied", ["tool"] = call.Name, ["message"] = ConfinementDenied.FixedMessage };
            await emitAckAsync(new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, ToolJson.Serialize(denied)), invCt).ConfigureAwait(false);
            return denied;
        }

        var cancelled = src is OperationCanceledException && invCt.IsCancellationRequested;
        var recoverable = src is FileNotFoundException or DirectoryNotFoundException or IOException or KeyNotFoundException or HttpRequestException or System.Net.Sockets.SocketException or TimeoutException or OperationCanceledException or ArgumentException or JsonException or InvalidOperationException;
        if (cancelled || src is UnauthorizedAccessException || src.Message.Contains("stamped caller", StringComparison.OrdinalIgnoreCase) || !recoverable)
        {
            if (!cancelled) { src.Data["AgentToolFailed"] = true; }
            tryEmit(new AgentTurnEvent.ToolFailed(call.CallId, call.Name, cancelled ? "tool_cancelled" : "tool_failed", cancelled ? "The tool call was interrupted." : src.Message));
            fault.Throw();
        }

        var errPayload = new Dictionary<string, object?> { ["isError"] = true, ["code"] = "tool_error", ["tool"] = call.Name, ["message"] = src.Message };
        await emitAckAsync(new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, ToolJson.Serialize(errPayload)), invCt).ConfigureAwait(false);
        return errPayload;
    }

    public static void WidenAfterToolCall(
        FunctionInvocationContext context, FunctionCallContent call, object? result, string serialized, TurnSession session)
    {
        var shouldRecompute = false;
        if (string.Equals(context.Function.Name, AgentTools.SearchName, StringComparison.Ordinal))
        {
            AgentToolSet.WidenFromNeuronsSearch(result, serialized, session.ToolSurface.RoutableTools, session.ToolSurface.ActiveTools, session.InitialOptions, context.Options, session.Logger);
            shouldRecompute = true;
        }
        else if (session.ToolSurface.OperationProxies is not null && ToolPolicy.TryExtractLaunchedAppId(context.Function.Name, call.Arguments) is { } appId)
        {
            AgentToolSet.WidenOperationsForLaunchedApp(appId, session.Edge, session.ToolSurface.OperationProxies, session.EffectivePlan.Conversation, session.ToolSurface.RoutableTools, session.ToolSurface.AllTools, session.ToolSurface.ActiveTools, session.AdditionalTools, session.InitialOptions, context.Options, session.Logger);
            shouldRecompute = true;
        }
        else if (string.Equals(context.Function.Name, AgentToolSet.ToolsSearchName, StringComparison.Ordinal))
        {
            shouldRecompute = true;
        }

        if (shouldRecompute) { session.RecalculateBudget(context.Options?.Instructions); }
    }
}

internal sealed class CallIdNormalizerChatClient(IChatClient inner, HashSet<string> seenCallIds, List<AITool> additionalTools) : DelegatingChatClient(inner)
{
    private int _seq;

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var msg in response.Messages) { Normalize(msg.Contents); }
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            Normalize(update.Contents);
            yield return update;
        }
    }

    private void Normalize(IList<AIContent> contents)
    {
        for (var i = 0; i < contents.Count; i++)
        {
            if (contents[i] is not FunctionCallContent call) { continue; }
            if (string.IsNullOrWhiteSpace(call.CallId) || !seenCallIds.Add(call.CallId))
            {
                var freshId = $"call_{Interlocked.Increment(ref _seq)}_{Guid.NewGuid().ToString("N")[..8]}";
                seenCallIds.Add(freshId);
                contents[i] = call = new FunctionCallContent(freshId, call.Name, call.Arguments);
            }

            if (!additionalTools.OfType<AIFunction>().Any(t => string.Equals(t.Name, call.Name, StringComparison.Ordinal)))
            {
                additionalTools.Add(new UnavailableToolFunction(call.Name));
            }
        }
    }
}

internal sealed class UnavailableToolFunction(string name) : AIFunction
{
    public override string Name => name;
    public override string Description => "Placeholder for an unavailable tool call.";
    protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) => ValueTask.FromResult<object?>(null);
}
