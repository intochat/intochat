using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Log;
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

namespace IntoChat.OS.Modules.AI.Voice;

// Cloud realtime function-call execution, per-session rate limiting, deduplication, and barge-in cancellation.
internal sealed class TalkToolDispatcher(
    Func<TalkEvent, CancellationToken, Task> sendEvent,
    IRealtimeClientSession session,
    Func<string, CancellationToken, Func<TalkTool, CancellationToken, Task>, Task<string>> executeBrainTurn,
    ILogger logger,
    int maxBrainTurnCalls = TalkToolDispatcher.MaxBrainTurnCallsPerSession,
    IReadOnlyDictionary<string, AIFunction>? curatedTools = null,
    Func<bool>? allowPrivateOwnerTools = null)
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
        TalkWebSocketTransport transport,
        IRealtimeClientSession session,
        IConversation conversation,
        IIntoChatOSBrains brains,
        string brainId,
        ILogger logger,
        IReadOnlyList<AITool>? curatedTools = null)
        => new(
            transport.SendEventAsync,
            session,
            (request, ct, onTool) => ExecuteBrainTurnAsync(conversation, brains, brainId, request, ct, onTool),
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
                description: "Search the owner's bilingual personal memory (Calendar meetings, Plaud recordings, summaries, and transcripts)."),
            AIFunctionFactory.Create(
                (string nameOrEmail, CancellationToken ct) =>
                    ExecutePersonalMemoryPersonBriefAsync(brain, brainId, nameOrEmail, ct),
                name: "personal_memory_person_brief",
                description: "Fetch a collaborator brief (organization, shared meetings, and open commitments) from RelateDB and personal memory."),
            AIFunctionFactory.Create(
                (string? calendarPath, string? plaudPath) =>
                    ExecutePersonalMemoryImportExportsAsync(brain, brainId, calendarPath, plaudPath),
                name: "personal_memory_import_exports",
                description: "Import Calendar and/or Plaud SQLite exports (folder or .sqlite file path, e.g. E:\\intochat\\exports\\calendar and E:\\intochat\\exports\\plaud) into RelateDB, vector memory, standing context, and tasks."),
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
        "name_or_email" => "nameOrEmail",
        "calendar_path" => "calendarPath",
        "plaud_path" => "plaudPath",
        "script_id" => "scriptId",
        "csharp_source" => "csharpSource",
        _ => raw,
    };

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
        return JsonSerializer.Serialize(hits);
    }

    private static async Task<string> ExecutePersonalMemoryPersonBriefAsync(
        INeuronProxies brain,
        BrainId brainId,
        string nameOrEmail,
        CancellationToken ct)
    {
        var memory = brain.Get<IPersonalMemory>(new NeuronId(brainId, "ai.personal-memory", IPersonalMemory.DefaultKey));
        var brief = await memory.PersonBrief(nameOrEmail, ct).ConfigureAwait(false);
        return brief is null ? "No collaborator brief found." : JsonSerializer.Serialize(brief);
    }

    private static async Task<string> ExecutePersonalMemoryImportExportsAsync(
        INeuronProxies brain,
        BrainId brainId,
        string? calendarPath,
        string? plaudPath)
    {
        var resolvedCalendar = ResolveSqliteExportPath(calendarPath, "calendar.sqlite");
        var resolvedPlaud = ResolveSqliteExportPath(plaudPath, "plaud.sqlite");
        var ingestor = brain.Get<IMemoryIngestor>(new NeuronId(brainId, "ai.memory-ingestor", IMemoryIngestor.DefaultKey));
        var report = await ingestor.ImportSqliteExports(resolvedCalendar, resolvedPlaud).ConfigureAwait(false);
        return JsonSerializer.Serialize(report);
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
        return JsonSerializer.Serialize(outcome);
    }

    private static async Task<string> ExecuteTasksCreateAsync(
        INeuronProxies brain,
        BrainId brainId,
        string title,
        string? description)
    {
        var tasks = brain.Get<ITasks>(ITasks.Key(brainId));
        var created = await tasks.Create(title, description ?? string.Empty).ConfigureAwait(false);
        return JsonSerializer.Serialize(created);
    }

    private static string? ResolveSqliteExportPath(string? pathOrDir, string defaultFileName)
    {
        if (string.IsNullOrWhiteSpace(pathOrDir)) { return null; }
        var trimmed = pathOrDir.Trim();
        if (trimmed.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase)) { return trimmed; }
        return Directory.Exists(trimmed) ? Path.Combine(trimmed, defaultFileName) : trimmed;
    }

    internal static async Task<string> ExecuteBrainTurnAsync(
        IConversation conversation,
        IIntoChatOSBrains brains,
        string brainId,
        string request,
        CancellationToken ct,
        Func<TalkTool, CancellationToken, Task>? onToolEvent = null)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(brains);
        ArgumentException.ThrowIfNullOrWhiteSpace(request);

        var watch = brains.Open(brainId);
        using var chat = new ConversationChatClient(conversation, watch, onToolEvent);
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
        CancellationToken sessionCt)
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
                    if (await ExecuteCallsAsync(calls, peekHeard, markDelegated, nextCts.Token, sessionCt).ConfigureAwait(false)
                        && !nextCts.IsCancellationRequested)
                    {
                        await session.SendAsync(new CreateResponseRealtimeClientMessage(), nextCts.Token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception error)
                {
                    logger.LogSwallowed(error, "running background voice tool execution");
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
        CancellationToken sessionCt = default)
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
            var resultText = await ExecuteSingleCallAsync(call, peekHeard, markDelegated, ct, sessionCt).ConfigureAwait(false);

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
        CancellationToken sessionCt)
    {
        if (allowPrivateOwnerTools is not null && !allowPrivateOwnerTools())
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
                    logger.LogSwallowed(error, $"executing curated voice tool '{call.Name}'");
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
            logger.LogSwallowed(error, "executing run_brain_turn from realtime voice session");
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

    private static void CancelSafe(CancellationTokenSource? cts)
    {
        if (cts is null) { return; }
        try { cts.Cancel(); }
        catch (ObjectDisposedException error)
        {
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger<TalkEvent>.Instance.LogSwallowed(error, "cancelling already-disposed voice tool token");
        }
    }
}
