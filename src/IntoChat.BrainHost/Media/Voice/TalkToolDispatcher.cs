using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Host.Brains;
using IntoChat.Modules.AI.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Voice;

internal sealed partial class TalkToolDispatcher(
    Func<TalkEvent, CancellationToken, Task> sendEvent,
    IRealtimeClientSession session,
    Func<string, CancellationToken, Func<TalkTool, CancellationToken, Task>, Task<string>> executeBrainTurn,
    ILogger? logger,
    int maxBrainTurnCalls = TalkToolDispatcher.MaxBrainTurnCallsPerSession,
    IReadOnlyDictionary<string, AIFunction>? curatedTools = null,
    Func<string?, bool>? allowPrivateOwnerTools = null,
    Func<string, bool, CancellationToken, Task<(bool Allowed, string? DenialReason)>>? authorizeLocalTool = null)
{
    internal const string BrainTurnToolName = "run_brain_turn";
    internal const int MaxBrainTurnCallsPerSession = 24;
    private const int MaxHandledToolCallsPerSession = 64;

    private readonly ConcurrentDictionary<string, byte> _handledCallIds = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private int _brainTurnCount;
    private CancellationTokenSource? _currentCts;
    private Task? _currentTask;

    internal static TalkToolDispatcher ForSession(
        TalkWebSocketTransport transport, IRealtimeClientSession session, ChatThreadHandle conversation, IIntoChatOSBrains brains,
        string brainId, ILogger logger, IReadOnlyList<AITool>? curatedTools = null, ILoggerFactory? loggerFactory = null,
        Caller? caller = null)
        => new(
            transport.SendEventAsync,
            session,
            (request, ct, onTool) => ExecuteBrainTurnAsync(conversation, brains, brainId, request, ct, onTool, loggerFactory?.CreateLogger<ConversationChatClient>()),
            logger,
            curatedTools: curatedTools?.OfType<AIFunction>()
                .Where(static f => !string.Equals(f.Name, BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(static f => f.Name, StringComparer.OrdinalIgnoreCase),
            authorizeLocalTool: caller is not null
                ? new Func<string, bool, CancellationToken, Task<(bool Allowed, string? DenialReason)>>((_, requiresPersonWrite, _) => TalkSessionBridge.EnforceLocalToolPolicyAsync(
                    caller.Brain, caller, requiresPersonWrite))
                : null);

    internal static AITool CreateBrainTurnTool()
        => AIFunctionFactory.Create(
            (string request) => request,
            name: BrainTurnToolName,
            description: "Delegate a request to the OS brain (DeepSeek + OS tools, memory, web search, and apps). Use this whenever the user asks to run tools, inspect memory, search the web, or open/build apps.");

    internal static IReadOnlyList<AITool> CreateCuratedVoiceTools(INeuronProxies brain, BrainId brainId)
        => TalkCuratedTools.CreateCuratedVoiceTools(brain, brainId);

    internal static Task<(bool Found, string Result)> TryExecuteCuratedToolAsync(
        INeuronProxies brain, BrainId brainId, string toolName, JsonElement? arguments, CancellationToken ct)
        => TalkCuratedTools.TryExecuteCuratedToolAsync(brain, brainId, toolName, arguments, ct);

    internal static Task<string> ExecuteBrainTurnAsync(
        ChatThreadHandle conversation, IIntoChatOSBrains brains, string brainId, string request, CancellationToken ct,
        Func<TalkTool, CancellationToken, Task>? onToolEvent = null, ILogger<ConversationChatClient>? chatLogger = null)
        => TalkBrainTurnExecutor.ExecuteAsync(conversation, brains, brainId, request, ct, onToolEvent, chatLogger);

    internal static string? ExtractToolRequest(FunctionCallContent call, string? fallbackHeard)
    {
        if (call.Arguments is { Count: > 0 } args)
        {
            if (args.TryGetValue("request", out var explicitArg) && TryReadNonEmpty(explicitArg, out var explicitText)) { return explicitText; }
            foreach (var entry in args.Values) { if (TryReadNonEmpty(entry, out var text)) { return text; } }
        }

        return fallbackHeard;
    }

    public void DispatchInBackground(
        IReadOnlyList<FunctionCallContent> calls, Func<string?> peekHeard, Action markDelegated,
        CancellationToken sessionCt, Func<string?>? peekSpeaker = null)
    {
        CancellationTokenSource? priorCts;
        var nextCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
        lock (_gate)
        {
            priorCts = _currentCts;
            _currentCts = nextCts;
            _currentTask = Task.Run(() => RunBackgroundBatchAsync(calls, peekHeard, markDelegated, nextCts, sessionCt, peekSpeaker), CancellationToken.None);
        }

        CancelSafe(priorCts);
    }

    private async Task RunBackgroundBatchAsync(
        IReadOnlyList<FunctionCallContent> calls, Func<string?> peekHeard, Action markDelegated,
        CancellationTokenSource nextCts, CancellationToken sessionCt, Func<string?>? peekSpeaker)
    {
        try
        {
            if (await ExecuteCallsAsync(calls, peekHeard, markDelegated, nextCts.Token, sessionCt, peekSpeaker).ConfigureAwait(false)
                && !nextCts.IsCancellationRequested)
            {
                await session.SendAsync(new CreateResponseRealtimeClientMessage(), nextCts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception error) when (error is HttpRequestException or IOException or System.Net.WebSockets.WebSocketException or InvalidOperationException or TimeoutException) { if (logger is not null) { WarnBackgroundExec(logger, error); } }
        finally
        {
            lock (_gate) { if (ReferenceEquals(_currentCts, nextCts)) { _currentCts = null; } }
            nextCts.Dispose();
        }
    }

    internal async Task<bool> ExecuteCallsAsync(
        IEnumerable<FunctionCallContent> calls, Func<string?> peekHeard, Action markDelegated,
        CancellationToken ct, CancellationToken sessionCt = default, Func<string?>? peekSpeaker = null)
    {
        var executedAny = false;
        foreach (var call in calls)
        {
            ct.ThrowIfCancellationRequested();
            var callId = string.IsNullOrWhiteSpace(call.CallId) ? Guid.NewGuid().ToString("N") : call.CallId;
            if (_handledCallIds.ContainsKey(callId) || (_handledCallIds.Count < MaxHandledToolCallsPerSession && !_handledCallIds.TryAdd(callId, 0)))
            {
                continue;
            }

            executedAny = true;
            await sendEvent(new TalkState("thinking"), sessionCt).ConfigureAwait(false);
            var resultText = await ExecuteSingleCallAsync(call, peekHeard, markDelegated, ct, sessionCt, peekSpeaker).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            await session.SendAsync(new CreateConversationItemRealtimeClientMessage(new RealtimeConversationItem([new FunctionResultContent(callId, resultText)])), ct).ConfigureAwait(false);
        }

        return executedAny;
    }

    public void CancelActive()
    {
        CancellationTokenSource? toCancel;
        lock (_gate) { toCancel = _currentCts; _currentCts = null; }
        CancelSafe(toCancel);
    }

    public async Task CancelAndDrainAsync()
    {
        CancellationTokenSource? toCancel;
        Task? toAwait;
        lock (_gate) { toCancel = _currentCts; _currentCts = null; toAwait = _currentTask; _currentTask = null; }
        CancelSafe(toCancel);
        if (toAwait is not null)
        {
            try { await toAwait.ConfigureAwait(false); }
            catch (OperationCanceledException ex) { _ = ex; }
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Voice tool boundary converts brain turn failure into spoken fallback text.")]
    private async Task<string> ExecuteSingleCallAsync(
        FunctionCallContent call, Func<string?> peekHeard, Action markDelegated,
        CancellationToken ct, CancellationToken sessionCt, Func<string?>? peekSpeaker)
    {
        if (allowPrivateOwnerTools is not null && !allowPrivateOwnerTools(peekSpeaker?.Invoke()))
        {
            return "Private owner memory and brain tools are disabled while multiple people or guests are in the call.";
        }
        if (authorizeLocalTool is not null)
        {
            var (allowed, denialReason) = await authorizeLocalTool(call.Name, RequiresPersonApproval(call), ct).ConfigureAwait(false);
            if (!allowed) { return denialReason ?? "Denied locally by brain capability policy."; }
        }
        if (!string.Equals(call.Name, BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
        {
            return await ExecuteCuratedCallAsync(call, markDelegated, ct).ConfigureAwait(false);
        }
        if (!TryReserveBrainTurn()) { return "Voice session tool call limit reached. Ask the user to start a new voice session or continue in text chat."; }
        var request = ExtractToolRequest(call, peekHeard());
        if (string.IsNullOrWhiteSpace(request)) { return "No request was provided for the brain turn."; }
        try
        {
            markDelegated();
            return await executeBrainTurn(request, ct, (tool, token) => { token.ThrowIfCancellationRequested(); return sendEvent(tool, sessionCt); }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) { if (logger is not null) { WarnBrainTurnFailed(logger, error); } return "I could not complete that action right now."; }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Voice tool boundary converts arbitrary curated tool failure into spoken error text.")]
    private async Task<string> ExecuteCuratedCallAsync(FunctionCallContent call, Action markDelegated, CancellationToken ct)
    {
        if (curatedTools is null || !curatedTools.TryGetValue(call.Name, out var curatedFn))
        {
            return $"Tool '{call.Name}' is not available in voice mode. Use '{BrainTurnToolName}' to delegate OS actions.";
        }

        try
        {
            markDelegated();
            var fnArgs = call.Arguments is null ? new AIFunctionArguments() : new AIFunctionArguments(call.Arguments);
            var result = await curatedFn.InvokeAsync(fnArgs, ct).ConfigureAwait(false);
            return result?.ToString() ?? "Done.";
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) { if (logger is not null) { LogCuratedVoiceToolFailed(logger, error, call.Name); } return $"Tool '{call.Name}' failed: {error.Message}"; }
    }

    private static bool RequiresPersonApproval(FunctionCallContent call)
        => !call.Name.StartsWith("get_", StringComparison.OrdinalIgnoreCase)
            && !call.Name.StartsWith("list_", StringComparison.OrdinalIgnoreCase)
            && !call.Name.StartsWith("read_", StringComparison.OrdinalIgnoreCase)
            && !call.Name.StartsWith("search_", StringComparison.OrdinalIgnoreCase);

    private bool TryReserveBrainTurn()
    {
        while (true)
        {
            var current = Volatile.Read(ref _brainTurnCount);
            if (current >= maxBrainTurnCalls) { return false; }
            if (Interlocked.CompareExchange(ref _brainTurnCount, current + 1, current) == current) { return true; }
        }
    }

    private static bool TryReadNonEmpty(object? value, out string text)
    {
        var raw = value is JsonElement json && json.ValueKind == JsonValueKind.String ? json.GetString() : value?.ToString();
        if (!string.IsNullOrWhiteSpace(raw)) { text = raw.Trim(); return true; }
        text = string.Empty;
        return false;
    }

    private void CancelSafe(CancellationTokenSource? cts)
    {
        if (cts is null) { return; }
        try { cts.Cancel(); }
        catch (ObjectDisposedException error) { if (logger is not null) { WarnDisposedCts(logger, error); } }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: executing curated voice tool '{ToolName}'")]
    private static partial void LogCuratedVoiceToolFailed(ILogger logger, Exception error, string toolName);
    [LoggerMessage(Level = LogLevel.Warning, Message = "running background voice tool execution")]
    private static partial void WarnBackgroundExec(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "executing run_brain_turn from realtime voice session")]
    private static partial void WarnBrainTurnFailed(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "cancelling already-disposed voice tool token")]
    private static partial void WarnDisposedCts(ILogger logger, Exception exception);
}
