using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class AgentToolCallMiddleware
{
    public static async ValueTask<object?> InvokeToolWithConcurrencyPolicyAsync(
        FunctionInvocationContext context, SemaphoreSlim writeToolGate, TurnPlan effectivePlan, ResolvedModel activeResolved,
        ModelDescriptor activeDescriptor, ChatOptions initialOptions, IReadOnlyList<ChatMessage> knowledgeMessages,
        ActiveToolSurface toolSurface, List<AITool> additionalTools, EdgeAuthority? edge, bool sensitiveTelemetry,
        Func<TurnCompactionBudget> getBudget, Action<TurnCompactionBudget> setBudget,
        Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync, Action<AgentTurnEvent> tryEmit,
        ILogger logger, CancellationToken invCt, IServiceProvider? services = null)
    {
        if (IsConcurrentReadOnlyTool(context.Function))
        {
            return await AgentTurnToolInvoker.InvokeToolAsync(
                context, effectivePlan, activeResolved, activeDescriptor, initialOptions, knowledgeMessages, toolSurface, additionalTools, edge, sensitiveTelemetry,
                getBudget, setBudget, emitAckAsync, tryEmit, logger, invCt, services).ConfigureAwait(false);
        }
        await writeToolGate.WaitAsync(invCt).ConfigureAwait(false);
        try
        {
            return await AgentTurnToolInvoker.InvokeToolAsync(
                context, effectivePlan, activeResolved, activeDescriptor, initialOptions, knowledgeMessages, toolSurface, additionalTools, edge, sensitiveTelemetry,
                getBudget, setBudget, emitAckAsync, tryEmit, logger, invCt, services).ConfigureAwait(false);
        }
        finally { writeToolGate.Release(); }
    }

    internal static bool IsConcurrentReadOnlyTool(AIFunction function)
    {
        if (function is ContractTool ct && ct.Schema.ReadOnly) { return true; }
        var name = function.Name;
        return name is "fs_read" or "fs_glob" or "fs_grep" or "os_shell_which" or "files_find" or "files_open"
            || name.EndsWith("_read_file", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_read", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_list", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_list_worktrees", StringComparison.OrdinalIgnoreCase)
            || name.Contains("_roslyn_diagnostics", StringComparison.OrdinalIgnoreCase)
            || name.Contains("_roslyn_search", StringComparison.OrdinalIgnoreCase)
            || name.Contains("_roslyn_outline", StringComparison.OrdinalIgnoreCase)
            || name.Contains("_roslyn_callers", StringComparison.OrdinalIgnoreCase)
            || name.Contains("_dart_outline", StringComparison.OrdinalIgnoreCase)
            || name.Contains("_dart_analyze", StringComparison.OrdinalIgnoreCase)
            || name.Contains("search_memory", StringComparison.OrdinalIgnoreCase)
            || name.Contains("read_memory", StringComparison.OrdinalIgnoreCase);
    }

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
        FunctionInvocationContext context, FunctionCallContent call, object? result, string serialized, TurnPlan effectivePlan,
        ResolvedModel activeResolved, ModelDescriptor activeDescriptor, ChatOptions initialOptions, IReadOnlyList<ChatMessage> knowledgeMessages,
        ActiveToolSurface toolSurface, List<AITool> additionalTools, EdgeAuthority? edge, Action<TurnCompactionBudget> setBudget, ILogger logger)
    {
        var shouldRecompute = false;
        if (string.Equals(context.Function.Name, AgentTools.SearchName, StringComparison.Ordinal))
        {
            AgentToolSet.WidenFromNeuronsSearch(result, serialized, toolSurface.RoutableTools, toolSurface.ActiveTools, initialOptions, context.Options, logger);
            shouldRecompute = true;
        }
        else if (toolSurface.OperationProxies is not null && ToolPolicy.TryExtractLaunchedAppId(context.Function.Name, call.Arguments) is { } appId)
        {
            AgentToolSet.WidenOperationsForLaunchedApp(appId, edge, toolSurface.OperationProxies, effectivePlan.Conversation, toolSurface.RoutableTools, toolSurface.AllTools, toolSurface.ActiveTools, additionalTools, initialOptions, context.Options, logger);
            shouldRecompute = true;
        }
        else if (string.Equals(context.Function.Name, AgentToolSet.ToolsSearchName, StringComparison.Ordinal) || string.Equals(context.Function.Name, AgentToolSet.ActivateArtCraftStudioName, StringComparison.Ordinal))
        { shouldRecompute = true; }
        if (shouldRecompute) { setBudget(TurnCompactionFactory.CalculateBudget(activeResolved, activeDescriptor, context.Options?.Instructions ?? initialOptions.Instructions, toolSurface.ActiveTools, knowledgeMessages)); }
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
