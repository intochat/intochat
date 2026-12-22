using System.ComponentModel;
using System.Diagnostics;
using DigitalBrain;
using IntoChat.OS.Neurons;
using IntoChat.OS.Signals.Watch;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

public sealed partial record McpOrchestrationAwaitResult(
    string OrchestrationId, string Phase, bool Settled, bool TimedOut, int DoneTasks, int TotalTasks,
    string? Error, string? BlockedQuestion, long ElapsedMs, Orchestration? Snapshot);

public sealed partial record McpChatTurnAwaitResult(
    string ThreadId, string? RunId, string Status, bool Settled, bool TimedOut, string ReplyText,
    string? ModelId, string[] ToolsCalled, string? Error, long Revision, long ElapsedMs);

[McpServerToolType]
internal sealed partial class ReactiveWaitTools(
    INeuronProxies brain,
    ISignalWatch watch,
    McpCaller caller,
    ILogger<ReactiveWaitTools> logger) : KernelToolBase(caller, logger)
{
    public const string OrchestrationAwaitName = "orchestration_await";
    public const string ChatWaitTurnName = "chat_wait_turn";
    public const string ChatAskAndWaitName = "chat_ask_and_wait";

    [McpServerTool(Name = OrchestrationAwaitName), Description("Reactively await an IOrchestrator run until it reaches a terminal phase (completed, failed, cancelled) or becomes blocked, using zero-polling ISignalWatch over OrchestrationChanged.")]
    public Task<CallToolResult> AwaitOrchestration(
        [Description("Durable orchestrationId returned by IOrchestrator.Start or InoWorkbench.StartCommandWork.")] string orchestrationId,
        [Description("Maximum seconds to wait before returning TimedOut=true with the latest snapshot (1..1800).")] int timeoutSeconds = 300,
        [Description("When true (default), return immediately if the orchestration enters 'blocked' awaiting approval or input.")] bool stopOnBlocked = true,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ReactiveWaitTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(orchestrationId);
            var cleanId = orchestrationId.Trim();
            var stamp = Stamp(OrchestrationAwaitName);
            var orch = brain.Get<IOrchestrator>(new NeuronId(stamp.Brain, "ai.orchestrator", cleanId));
            var result = await AwaitOrchestrationCoreAsync(orch, watch, cleanId, timeoutSeconds, stopOnBlocked, Logger, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.McpOrchestrationAwaitResult);
        });

    [McpServerTool(Name = ChatWaitTurnName), Description("Reactively await an in-flight conversation run (from IChatWorkspace.SendMessage or IConversation.Say) until the assistant turn settles, returning the final reply and tool trace with zero polling.")]
    public Task<CallToolResult> WaitTurn(
        [Description("Thread id (e.g. 'main' or 'c-...') or canonical thread wire.")] string threadId,
        [Description("Run id returned by SendMessage or Say.")] string runId,
        [Description("Maximum seconds to wait before returning TimedOut=true (1..1800).")] int timeoutSeconds = 300,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ReactiveWaitTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(runId);
            var stamp = Stamp(ChatWaitTurnName);
            var cleanThreadId = string.IsNullOrWhiteSpace(threadId) ? "main" : threadId.Trim();
            var conv = await ResolveConversationProxyAsync(brain, stamp.Brain, cleanThreadId, cancellationToken).ConfigureAwait(false);
            var result = await AwaitConversationRunCoreAsync(
                conv, watch, cleanThreadId, runId.Trim(), startSayAsync: null, timeoutSeconds, Logger, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.McpChatTurnAwaitResult);
        });

    [McpServerTool(Name = ChatAskAndWaitName), Description("Send a message to @Ino (or a seated thread assistant) via IChatWorkspace.SendMessage and reactively await turn completion in one zero-polling call.")]
    public Task<CallToolResult> AskAndWait(
        [Description("Message prompt to send to the thread.")] string text,
        [Description("Target thread id (defaults to 'main').")] string threadId = "main",
        [Description("Optional explicit model id override.")] string? model = null,
        [Description("Optional idempotency clientMessageId.")] string? clientMessageId = null,
        [Description("Maximum seconds to wait for the assistant reply (1..1800).")] int timeoutSeconds = 300,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ReactiveWaitTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            var stamp = Stamp(ChatAskAndWaitName);
            var cleanThreadId = string.IsNullOrWhiteSpace(threadId) ? "main" : threadId.Trim();
            var conv = await EnsureConversationProxyAsync(stamp.Brain, cleanThreadId, cancellationToken).ConfigureAwait(false);
            ModelId? explicitModel = string.IsNullOrWhiteSpace(model) ? null : new ModelId(model.Trim());
            var chatWorkspace = brain.Get<IChatWorkspace>(ChatWorkspaceDefaults.Id(stamp.Brain));
            var result = await AwaitConversationRunCoreAsync(
                conv, watch, cleanThreadId, existingRunId: null,
                async ct => (await chatWorkspace.SendMessage(cleanThreadId, text, explicitModel, null, clientMessageId, null, ct).ConfigureAwait(false)).RunId,
                timeoutSeconds, Logger, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.McpChatTurnAwaitResult);
        });

    internal static async Task<McpOrchestrationAwaitResult> AwaitOrchestrationCoreAsync(
        IOrchestrator orch, ISignalWatch watch, string orchestrationId, int timeoutSeconds, bool stopOnBlocked, ILogger logger, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        return await ReactiveWaitCore.AwaitSignalStreamAsync<OrchestrationChanged, McpOrchestrationAwaitResult>(
            orch, watch, timeoutSeconds,
            sig => string.Equals(sig.Orchestration.Id, orchestrationId, StringComparison.Ordinal),
            _ => Task.FromResult<McpOrchestrationAwaitResult?>(null),
            async waitCt =>
            {
                var snap = await orch.Inspect(orchestrationId, waitCt).ConfigureAwait(false)
                    ?? throw new KeyNotFoundException($"Orchestration '{orchestrationId}' was not found.");
                return IsOrchestrationSettled(snap, stopOnBlocked) ? ToOrchestrationResult(snap, true, false, sw.ElapsedMilliseconds) : null;
            },
            async (elapsed, token) => BuildOrchestrationFallback(await orch.Inspect(orchestrationId, token).ConfigureAwait(false), orchestrationId, stopOnBlocked, true, elapsed, "Timed out waiting for orchestration."),
            async (elapsed, token) => BuildOrchestrationFallback(await orch.Inspect(orchestrationId, token).ConfigureAwait(false), orchestrationId, stopOnBlocked, false, elapsed, "Signal stream ended."),
            ex => Warn_watching_OrchestrationChanged_signals(logger, ex),
            ct).ConfigureAwait(false);
    }

    internal static Task<McpChatTurnAwaitResult> AwaitConversationRunCoreAsync(
        IConversation conversation, ISignalWatch watch, string threadId, string? existingRunId,
        Func<CancellationToken, Task<string?>>? startSayAsync, int timeoutSeconds, ILogger logger, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var runId = existingRunId;
        var clampedSeconds = Math.Clamp(timeoutSeconds, 1, 1_800);
        return ReactiveWaitCore.AwaitSignalStreamAsync<ConversationChanged, McpChatTurnAwaitResult>(
            conversation, watch, timeoutSeconds, _ => true,
            async waitCt =>
            {
                if (startSayAsync is not null) { runId = await startSayAsync(waitCt).ConfigureAwait(false); }
                if (!string.IsNullOrWhiteSpace(runId)) { return null; }
                var snapView = await conversation.Read().WaitAsync(waitCt).ConfigureAwait(false);
                return new McpChatTurnAwaitResult(threadId, null, "no-run", true, false, string.Empty, null, [], null, snapView.Revision, sw.ElapsedMilliseconds);
            },
            async waitCt => TryProjectClosedRun(await conversation.Read().WaitAsync(waitCt).ConfigureAwait(false), threadId, runId!, sw.ElapsedMilliseconds, out var settled) ? settled : null,
            async (elapsed, token) => BuildChatTimeoutResult(await conversation.Read().WaitAsync(token).ConfigureAwait(false), threadId, runId, clampedSeconds, elapsed),
            async (elapsed, token) => BuildChatClosedResult(await conversation.Read().WaitAsync(token).ConfigureAwait(false), threadId, runId, elapsed),
            ex => Warn_watching_ConversationChanged_signals(logger, ex), ct);
    }

    private async Task<IConversation> EnsureConversationProxyAsync(BrainId ownBrain, string cleanThreadId, CancellationToken ct)
    {
        var dir = brain.Get<IThreadDirectory>(new NeuronId(ownBrain, Threads.Type, IThreadDirectory.DefaultKey));
        var entry = await dir.Get(cleanThreadId).WaitAsync(ct).ConfigureAwait(false);
        if (entry is null && !NeuronId.TryParse(cleanThreadId, out _)) { entry = await dir.Open(cleanThreadId).WaitAsync(ct).ConfigureAwait(false); }
        var convId = entry?.Thread is { IsEmpty: false } t
            ? t
            : (ThreadRef.TryParse(cleanThreadId, out var parsed) ? parsed.ToNeuronId() : ThreadRef.Local(ownBrain, cleanThreadId).ToNeuronId());
        return brain.Get<IConversation>(convId);
    }

    private static bool IsOrchestrationSettled(Orchestration snap, bool haltOnBlocked)
        => snap.IsTerminal || (haltOnBlocked && snap.Phase == TaskPhase.Blocked);

    private static McpOrchestrationAwaitResult BuildOrchestrationFallback(
        Orchestration? latest, string orchestrationId, bool stopOnBlocked, bool timedOut, long elapsedMs, string missingReason)
    {
        if (latest is not null && IsOrchestrationSettled(latest, stopOnBlocked)) { return ToOrchestrationResult(latest, settled: true, timedOut: false, elapsedMs); }
        return latest is not null
            ? ToOrchestrationResult(latest, settled: false, timedOut: timedOut, elapsedMs)
            : new McpOrchestrationAwaitResult(orchestrationId, "unknown", false, timedOut, 0, 0, missingReason, null, elapsedMs, null);
    }

    private static McpChatTurnAwaitResult BuildChatTimeoutResult(
        ConversationView latest, string threadId, string? runId, int clampedSeconds, long elapsedMs)
    {
        if (runId is not null && TryProjectClosedRun(latest, threadId, runId, elapsedMs, out var justClosed)) { return justClosed; }
        var partialReply = latest.Active is { } active && active.RunId == runId ? active.Reply ?? string.Empty : string.Empty;
        var partialTools = runId is null ? [] : ExtractRunTools(latest, runId);
        return new McpChatTurnAwaitResult(
            threadId, runId, "running", Settled: false, TimedOut: true, partialReply, latest.Active?.Model?.Model,
            partialTools, $"Timed out after {clampedSeconds}s while run '{runId}' is still executing.", latest.Revision, elapsedMs);
    }

    private static McpChatTurnAwaitResult BuildChatClosedResult(
        ConversationView finalView, string threadId, string? runId, long elapsedMs)
    {
        if (runId is not null && TryProjectClosedRun(finalView, threadId, runId, elapsedMs, out var finalClosed)) { return finalClosed; }
        return new McpChatTurnAwaitResult(threadId, runId, "unknown", false, false, string.Empty, null, [], "Watch stream closed before run settled.", finalView.Revision, elapsedMs);
    }

    private static bool TryProjectClosedRun(
        ConversationView view, string threadId, string runId, long elapsedMs, out McpChatTurnAwaitResult result)
    {
        result = default!;
        if (view.Active is { } active && string.Equals(active.RunId, runId, StringComparison.Ordinal)) { return false; }
        var finalSaid = view.Entries.OfType<Said>().LastOrDefault(e => e.Id == EntryIds.Reply(runId));
        var closedRun = view.Runs.LastOrDefault(r => string.Equals(r.RunId, runId, StringComparison.Ordinal));
        if (finalSaid is null && closedRun is null) { return false; }
        result = new McpChatTurnAwaitResult(
            threadId, runId, closedRun?.Status.ToString().ToLowerInvariant() ?? "completed",
            Settled: true, TimedOut: false, finalSaid?.Text ?? closedRun?.Reply ?? string.Empty,
            finalSaid?.Model?.Value ?? closedRun?.Model?.Model, ExtractRunTools(view, runId, closedRun),
            closedRun?.Error, view.Revision, elapsedMs);
        return true;
    }

    private static string[] ExtractRunTools(ConversationView view, string runId, AgentRun? closedRun = null)
    {
        var fromEntries = view.Entries
            .Where(e => string.Equals(EntryIds.RunOf(e.Id), runId, StringComparison.Ordinal))
            .OfType<Called>().Where(static c => !string.IsNullOrWhiteSpace(c.Tool)).Select(static c => c.Tool).ToArray();
        if (fromEntries.Length > 0) { return fromEntries; }
        return closedRun?.ToolCalls is { Length: > 0 } tc
            ? tc.Where(static c => !string.IsNullOrWhiteSpace(c.Name)).Select(static c => c.Name).ToArray()
            : [];
    }

    private static McpOrchestrationAwaitResult ToOrchestrationResult(Orchestration snap, bool settled, bool timedOut, long elapsedMs)
        => new(snap.Id, snap.Phase.ToString().ToLowerInvariant(), settled, timedOut, snap.DoneTasks, snap.TotalTasks, snap.Error, snap.BlockedQuestion, elapsedMs, snap);

    private static async Task<IConversation> ResolveConversationProxyAsync(INeuronProxies brain, BrainId ownBrain, string cleanThreadId, CancellationToken ct)
    {
        var dir = brain.Get<IThreadDirectory>(new NeuronId(ownBrain, Threads.Type, IThreadDirectory.DefaultKey));
        var entry = await dir.Get(cleanThreadId).WaitAsync(ct).ConfigureAwait(false);
        var convId = entry?.Thread is { IsEmpty: false } t
            ? t
            : (ThreadRef.TryParse(cleanThreadId, out var parsed) ? parsed.ToNeuronId() : ThreadRef.Local(ownBrain, cleanThreadId).ToNeuronId());
        return brain.Get<IConversation>(convId);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "watching OrchestrationChanged signals in orchestration_await")]
    private static partial void Warn_watching_OrchestrationChanged_signals(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "watching ConversationChanged signals in chat_wait_turn")]
    private static partial void Warn_watching_ConversationChanged_signals(ILogger logger, Exception exception);
}
