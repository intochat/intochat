using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Voice;

// Cloud realtime function-call execution, per-session rate limiting, deduplication, and barge-in cancellation.
internal sealed partial class TalkToolDispatcher(
    Func<TalkEvent, CancellationToken, Task> sendEvent,
    IRealtimeClientSession session,
    Func<string, CancellationToken, Func<TalkTool, CancellationToken, Task>, Task<string>> executeBrainTurn,
    ILogger logger,
    int maxBrainTurnCalls = TalkToolDispatcher.MaxBrainTurnCallsPerSession,
    IReadOnlyDictionary<string, AIFunction>? curatedTools = null,
    Func<string?, bool>? allowPrivateOwnerTools = null)
{
    internal const string BrainTurnToolName = "run_brain_turn";
    internal const int MaxBrainTurnCallsPerSession = 24;
    private const int MaxHandledToolCallsPerSession = 64;

    private readonly ILogger _logger = logger ?? NullLogger<TalkToolDispatcher>.Instance;
    private readonly ConcurrentDictionary<string, byte> _handledCallIds = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private int _brainTurnCount;
    private CancellationTokenSource? _currentCts;
    private Task? _currentTask;

    internal static TalkToolDispatcher ForSession(
        TalkWebSocketTransport transport,
        IRealtimeClientSession session,
        IConversation conversation,
        IIntoChatOSBrains brains,
        string brainId,
        ILogger logger,
        IReadOnlyList<AITool>? curatedTools = null,
        ILoggerFactory? loggerFactory = null)
        => new(
            transport.SendEventAsync,
            session,
            (request, ct, onTool) => ExecuteBrainTurnAsync(conversation, brains, brainId, request, ct, onTool, loggerFactory?.CreateLogger<ConversationChatClient>()),
            logger,
            curatedTools: curatedTools?
                .OfType<AIFunction>()
                .Where(f => !string.Equals(f.Name, BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase));

    internal static AITool CreateBrainTurnTool()
        => AIFunctionFactory.Create(
            (string request) => request,
            name: BrainTurnToolName,
            description: "Delegate a request to the OS brain (DeepSeek + OS tools, memory, web search, and apps). Use this whenever the user asks to run tools, inspect memory, search the web, or open/build apps.");

    /// <summary>
    /// Curated direct S2S voice tools registered alongside <see cref="BrainTurnToolName"/>
    /// so Realtime voice sessions directly execute <see cref="IPersonalMemory"/>,
    /// <see cref="IBehaviorAuthoring"/>, and <see cref="ITasks"/> neurons without echo stubs.
    /// </summary>
    internal static IReadOnlyList<AITool> CreateCuratedVoiceTools(INeuronProxies brain, BrainId brainId)
    {
        ArgumentNullException.ThrowIfNull(brain);

        return
        [
            CreateBrainTurnTool(),
            AIFunctionFactory.Create(
                (string query, string? person, int limit, CancellationToken ct) =>
                    ExecutePersonalMemorySearchAsync(brain, brainId, query, person, limit, ct),
                name: "personal_memory_search",
                description: "Search the owner's bilingual personal memory (Calendar meetings, Plaud recordings, call transcripts, and chat episodes), returning snippets and MemoryId pointers."),
            AIFunctionFactory.Create(
                (string memoryId, CancellationToken ct) =>
                    ExecutePersonalMemoryReadEntryAsync(brain, brainId, memoryId, ct),
                name: "personal_memory_read",
                description: "Read the full authoritative transcript, decisions, and action items of a memory grain from Blob storage by its MemoryId."),
            AIFunctionFactory.Create(
                (string nameOrEmail, CancellationToken ct) =>
                    ExecutePersonalMemoryPersonBriefAsync(brain, brainId, nameOrEmail, ct),
                name: "personal_memory_person_brief",
                description: "Fetch a collaborator brief (organization, shared meetings, and open commitments) from RelateDB and personal memory."),
            AIFunctionFactory.Create(
                (string scriptId, string title, string csharpSource, CancellationToken ct) =>
                    ExecuteBehaviorAuthoringProposeAsync(brain, brainId, scriptId, title, csharpSource, ct),
                name: "behavior_authoring_propose",
                description: "Compile and propose a sandboxed C# reactive behavior script for owner approval."),
            AIFunctionFactory.Create(
                (string title, string description) =>
                    ExecuteTasksCreateAsync(brain, brainId, title, description),
                name: "tasks_create",
                description: "Create a durable task on the owner's task board."),
        ];
    }

    internal static async Task<(bool Found, string Result)> TryExecuteCuratedToolAsync(
        INeuronProxies brain,
        BrainId brainId,
        string toolName,
        JsonElement? arguments,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(brain);
        if (string.IsNullOrWhiteSpace(toolName) || string.Equals(toolName.Trim(), BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
        {
            return (false, string.Empty);
        }

        var fn = CreateCuratedVoiceTools(brain, brainId)
            .OfType<AIFunction>()
            .FirstOrDefault(f => string.Equals(f.Name, toolName.Trim(), StringComparison.OrdinalIgnoreCase));
        if (fn is null)
        {
            return (false, string.Empty);
        }

        var argDict = new AIFunctionArguments();
        if (arguments is { ValueKind: JsonValueKind.Object } obj)
        {
            foreach (var prop in obj.EnumerateObject())
            {
                argDict[NormalizeCamelArg(prop.Name)] = prop.Value;
            }
        }

        var result = await fn.InvokeAsync(argDict, ct).ConfigureAwait(false);
        return (true, result?.ToString() ?? string.Empty);
    }

    private static string NormalizeCamelArg(string raw) => raw switch
    {
        "memory_id" => "memoryId",
        "name_or_email" => "nameOrEmail",
        "script_id" => "scriptId",
        "csharp_source" => "csharpSource",
        _ => raw,
    };

    private static async Task<string> ExecutePersonalMemoryReadEntryAsync(
        INeuronProxies brain,
        BrainId brainId,
        string memoryId,
        CancellationToken ct)
    {
        var memory = brain.Get<IPersonalMemory>(new NeuronId(brainId, "ai.personal-memory", IPersonalMemory.DefaultKey));
        var entry = await memory.ReadEntry(memoryId, ct).ConfigureAwait(false);
        return entry is null ? $"Memory '{memoryId}' was not found." : JsonSerializer.Serialize(entry, AiModulePascalJsonContext.Default.MemoryEntryRecord);
    }

    private static async Task<string> ExecutePersonalMemorySearchAsync(
        INeuronProxies brain,
        BrainId brainId,
        string query,
        string? person,
        int limit,
        CancellationToken ct)
    {
        var memory = brain.Get<IPersonalMemory>(new NeuronId(brainId, "ai.personal-memory", IPersonalMemory.DefaultKey));
        var hits = await memory.Search(
            new PersonalMemorySearchRequest(query, Person: person, Limit: limit <= 0 ? 8 : Math.Min(limit, 20)),
            ct).ConfigureAwait(false);
        return JsonSerializer.Serialize(hits, AiModulePascalJsonContext.Default.PersonalMemoryHitArray);
    }

    private static async Task<string> ExecutePersonalMemoryPersonBriefAsync(
        INeuronProxies brain,
        BrainId brainId,
        string nameOrEmail,
        CancellationToken ct)
    {
        var memory = brain.Get<IPersonalMemory>(new NeuronId(brainId, "ai.personal-memory", IPersonalMemory.DefaultKey));
        var brief = await memory.PersonBrief(nameOrEmail, ct).ConfigureAwait(false);
        return brief is null ? "No collaborator brief found." : JsonSerializer.Serialize(brief, AiModulePascalJsonContext.Default.PersonBriefResult);
    }

    private static async Task<string> ExecuteBehaviorAuthoringProposeAsync(
        INeuronProxies brain,
        BrainId brainId,
        string scriptId,
        string title,
        string csharpSource,
        CancellationToken ct)
    {
        var authoring = brain.Get<IBehaviorAuthoring>(new NeuronId(brainId, "behavior.authoring", IBehaviorAuthoring.DefaultKey));
        var outcome = await authoring.ProposeScript(
            new BehaviorScriptProposal(scriptId, title, title, "voice-authored", csharpSource),
            ct).ConfigureAwait(false);
        return JsonSerializer.Serialize(outcome, AiModulePascalJsonContext.Default.BehaviorProposalOutcome);
    }

    private static async Task<string> ExecuteTasksCreateAsync(
        INeuronProxies brain,
        BrainId brainId,
        string title,
        string? description)
    {
        var tasks = brain.Get<ITasks>(ITasks.Key(brainId));
        var created = await tasks.Create(title, description ?? string.Empty).ConfigureAwait(false);
        return JsonSerializer.Serialize(created, AiModulePascalJsonContext.Default.TaskRecord);
    }

    internal static async Task<string> ExecuteBrainTurnAsync(
        IConversation conversation,
        IIntoChatOSBrains brains,
        string brainId,
        string request,
        CancellationToken ct,
        Func<TalkTool, CancellationToken, Task>? onToolEvent = null,
        ILogger<ConversationChatClient>? chatLogger = null)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(brains);
        ArgumentException.ThrowIfNullOrWhiteSpace(request);

        var watch = brains.Open(brainId);
        using var chat = new ConversationChatClient(conversation, watch, onToolEvent is null ? null : (ev, token) => onToolEvent(new TalkTool(ev.Id, ev.Name, ev.Status, ev.Label), token), chatLogger);
        var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, request)], options: null, ct).ConfigureAwait(false);
        var text = response.Text?.Trim();
        return string.IsNullOrWhiteSpace(text) ? "Done." : text;
    }

    internal static string? ExtractToolRequest(FunctionCallContent call, string? fallbackHeard)
    {
        if (call.Arguments is { Count: > 0 } args)
        {
            if (args.TryGetValue("request", out var explicitArg) && TryReadNonEmpty(explicitArg, out var explicitText))
            {
                return explicitText;
            }

            foreach (var entry in args.Values)
            {
                if (TryReadNonEmpty(entry, out var text)) { return text; }
            }
        }

        return fallbackHeard;
    }

    public void DispatchInBackground(
        IReadOnlyList<FunctionCallContent> calls,
        Func<string?> peekHeard,
        Action markDelegated,
        CancellationToken sessionCt,
        Func<string?>? peekSpeaker = null)
    {
        CancellationTokenSource? priorCts;
        var nextCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
        lock (_gate)
        {
            priorCts = _currentCts;
            _currentCts = nextCts;
            _currentTask = Task.Run(async () =>
            {
                try
                {
                    if (await ExecuteCallsAsync(calls, peekHeard, markDelegated, nextCts.Token, sessionCt, peekSpeaker).ConfigureAwait(false)
                        && !nextCts.IsCancellationRequested)
                    {
                        await session.SendAsync(new CreateResponseRealtimeClientMessage(), nextCts.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception error)
                {
                    Warn_running_background_voice_tool_execut(_logger, error);
                }
                finally
                {
                    lock (_gate)
                    {
                        if (ReferenceEquals(_currentCts, nextCts)) { _currentCts = null; }
                    }

                    nextCts.Dispose();
                }
            }, CancellationToken.None);
        }

        CancelSafe(priorCts);
    }

    internal async Task<bool> ExecuteCallsAsync(
        IEnumerable<FunctionCallContent> calls,
        Func<string?> peekHeard,
        Action markDelegated,
        CancellationToken ct,
        CancellationToken sessionCt = default,
        Func<string?>? peekSpeaker = null)
    {
        var executedAny = false;
        foreach (var call in calls)
        {
            ct.ThrowIfCancellationRequested();
            var callId = string.IsNullOrWhiteSpace(call.CallId) ? Guid.NewGuid().ToString("N") : call.CallId;
            if (_handledCallIds.ContainsKey(callId)
                || (_handledCallIds.Count < MaxHandledToolCallsPerSession && !_handledCallIds.TryAdd(callId, 0)))
            {
                continue;
            }

            executedAny = true;
            ct.ThrowIfCancellationRequested();
            await sendEvent(new TalkState("thinking"), sessionCt).ConfigureAwait(false);
            var resultText = await ExecuteSingleCallAsync(call, peekHeard, markDelegated, ct, sessionCt, peekSpeaker).ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();
            await session.SendAsync(
                new CreateConversationItemRealtimeClientMessage(
                    new RealtimeConversationItem([new FunctionResultContent(callId, resultText)])),
                ct).ConfigureAwait(false);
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
            catch (OperationCanceledException) { }
        }
    }

    private async Task<string> ExecuteSingleCallAsync(
        FunctionCallContent call,
        Func<string?> peekHeard,
        Action markDelegated,
        CancellationToken ct,
        CancellationToken sessionCt,
        Func<string?>? peekSpeaker = null)
    {
        // The gate follows the speaker who started this turn, not the call's general audience.
        if (allowPrivateOwnerTools is not null && !allowPrivateOwnerTools(peekSpeaker?.Invoke()))
        {
            return "Private owner memory and brain tools are disabled while multiple people or guests are in the call.";
        }

        if (!string.Equals(call.Name, BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
        {
            if (curatedTools is not null && curatedTools.TryGetValue(call.Name, out var curatedFn))
            {
                try
                {
                    markDelegated();
                    var fnArgs = call.Arguments is null ? new AIFunctionArguments() : new AIFunctionArguments(call.Arguments);
                    var result = await curatedFn.InvokeAsync(fnArgs, ct).ConfigureAwait(false);
                    return result?.ToString() ?? "Done.";
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception error)
                {
                    LogCuratedVoiceToolFailed(_logger, error, call.Name);
                    return $"Tool '{call.Name}' failed: {error.Message}";
                }
            }

            return $"Tool '{call.Name}' is not available in voice mode. Use '{BrainTurnToolName}' to delegate OS actions.";
        }

        if (!TryReserveBrainTurn())
        {
            return "Voice session tool call limit reached. Ask the user to start a new voice session or continue in text chat.";
        }

        var request = ExtractToolRequest(call, peekHeard());
        if (string.IsNullOrWhiteSpace(request))
        {
            return "No request was provided for the brain turn.";
        }

        try
        {
            markDelegated();
            return await executeBrainTurn(request, ct, (tool, token) =>
            {
                token.ThrowIfCancellationRequested();
                return sendEvent(tool, sessionCt);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            Warn_executing_run_brain_turn_from_realti(_logger, error);
            return "I could not complete that action right now.";
        }
    }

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
        if (!string.IsNullOrWhiteSpace(raw))
        {
            text = raw.Trim();
            return true;
        }

        text = string.Empty;
        return false;
    }

    private void CancelSafe(CancellationTokenSource? cts)
    {
        if (cts is null) { return; }
        try { cts.Cancel(); }
        catch (ObjectDisposedException error)
        {
            Warn_cancelling_already_disposed_voice_to(_logger, error);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: executing curated voice tool '{ToolName}'")]
    private static partial void LogCuratedVoiceToolFailed(ILogger logger, Exception error, string toolName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "running background voice tool execution")]
    private static partial void Warn_running_background_voice_tool_execut(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "executing run_brain_turn from realtime voice session")]
    private static partial void Warn_executing_run_brain_turn_from_realti(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "cancelling already-disposed voice tool token")]
    private static partial void Warn_cancelling_already_disposed_voice_to(ILogger logger, Exception exception);
}
