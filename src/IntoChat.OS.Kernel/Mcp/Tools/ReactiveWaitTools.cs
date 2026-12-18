using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Channels;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Signals.Watch;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

public sealed partial record McpWorkAwaitResult(
    string WorkId,
    string Phase,
    bool Settled,
    bool TimedOut,
    int Done,
    int Total,
    long Cursor,
    string? Error,
    string? BlockedPrompt,
    long ElapsedMs,
    WorkSnapshot? Snapshot);

public sealed partial record McpChatTurnAwaitResult(
    string ThreadId,
    string? RunId,
    string Status,
    bool Settled,
    bool TimedOut,
    string ReplyText,
    string? ModelId,
    string[] ToolsCalled,
    string? Error,
    long Revision,
    long ElapsedMs);

/// <summary>
/// Event-driven, zero-polling MCP completion tools backed by <see cref="ISignalWatch"/> so MCP and CLI callers
/// await durable <see cref="IWork"/> transitions or <see cref="IConversation"/> assistant turns reactively
/// with zero sleep/polling loops.
/// </summary>
[McpServerToolType]
internal sealed partial class ReactiveWaitTools(
    INeuronProxies brain,
    ISignalWatch watch,
    McpCaller caller,
    ILogger<ReactiveWaitTools> logger)
{
    private const int MinTimeoutSeconds = 1;
    private const int MaxTimeoutSeconds = 1_800;

    public const string WorkAwaitName = "work_await";
    public const string ChatWaitTurnName = "chat_wait_turn";
    public const string ChatAskAndWaitName = "chat_ask_and_wait";

    private readonly ILogger _logger = logger;

    [McpServerTool(Name = WorkAwaitName), Description("Reactively await a durable IWork item until it reaches a terminal phase (completed, failed, cancelled) or becomes blocked, using zero-polling ISignalWatch over WorkChanged.")]
    public Task<CallToolResult> AwaitWork(
        [Description("Durable workId returned by IWork.Begin, IngestSource, InoWorkbench, or a turn.")] string workId,
        [Description("Maximum seconds to wait before returning TimedOut=true with the latest snapshot (1..1800).")] int timeoutSeconds = 300,
        [Description("When true (default), return immediately if the work item enters 'blocked' awaiting approval or input.")] bool stopOnBlocked = true,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ReactiveWaitTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(workId);
            var stamp = caller.Stamp(WorkAwaitName);
            var cleanWorkId = workId.Trim();
            var work = brain.Get<IWork>(new NeuronId(stamp.Brain, "ai.work", IWork.DefaultKey));
            var result = await AwaitWorkCoreAsync(work, watch, cleanWorkId, timeoutSeconds, stopOnBlocked, _logger, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.McpWorkAwaitResult);
        }, _logger);

    [McpServerTool(Name = ChatWaitTurnName), Description("Reactively await an in-flight conversation run (from IChatWorkspace.SendMessage or IConversation.Say) until the assistant turn settles, returning the final reply and tool trace with zero polling.")]
    public Task<CallToolResult> WaitTurn(
        [Description("Thread id (e.g. 'main' or 'c-...') or canonical thread wire.")] string threadId,
        [Description("Run id returned by SendMessage or Say.")] string runId,
        [Description("Maximum seconds to wait before returning TimedOut=true (1..1800).")] int timeoutSeconds = 300,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ReactiveWaitTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(runId);
            var stamp = caller.Stamp(ChatWaitTurnName);
            var cleanThreadId = string.IsNullOrWhiteSpace(threadId) ? "main" : threadId.Trim();
            var conv = await ResolveConversationProxyAsync(brain, stamp.Brain, cleanThreadId, cancellationToken).ConfigureAwait(false);
            var result = await AwaitConversationRunCoreAsync(
                conv,
                watch,
                cleanThreadId,
                runId.Trim(),
                startSayAsync: null,
                timeoutSeconds,
                _logger,
                cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.McpChatTurnAwaitResult);
        }, _logger);

    [McpServerTool(Name = ChatAskAndWaitName), Description("Send a message to @Ino (or a seated thread assistant) via IChatWorkspace.SendMessage and reactively await turn completion in one zero-polling call.")]
    public Task<CallToolResult> AskAndWait(
        [Description("Message prompt to send to the thread.")] string text,
        [Description("Target thread id (defaults to 'main').")] string threadId = "main",
        [Description("Optional explicit model id override.")] string? model = null,
        [Description("Optional idempotency clientMessageId.")] string? clientMessageId = null,
        [Description("Maximum seconds to wait for the assistant reply (1..1800).")] int timeoutSeconds = 300,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ReactiveWaitTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            var stamp = caller.Stamp(ChatAskAndWaitName);
            var cleanThreadId = string.IsNullOrWhiteSpace(threadId) ? "main" : threadId.Trim();
            var chatWorkspace = brain.Get<IChatWorkspace>(ChatWorkspaceDefaults.Id(stamp.Brain));

            // Ensure thread exists so we subscribe to its exact IConversation BEFORE SendMessage fires the turn!
            var dir = brain.Get<IThreadDirectory>(new NeuronId(stamp.Brain, Threads.Type, IThreadDirectory.DefaultKey));
            var entry = await dir.Get(cleanThreadId).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (entry is null && !NeuronId.TryParse(cleanThreadId, out _))
            {
                entry = await dir.Open(cleanThreadId).WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            var convId = entry?.Thread is { } t
                ? t
                : (ThreadRef.TryParse(cleanThreadId, out var parsed) ? parsed.ToNeuronId() : ThreadRef.Local(stamp.Brain, cleanThreadId).ToNeuronId());
            var conv = brain.Get<IConversation>(convId);
            ModelId? explicitModel = string.IsNullOrWhiteSpace(model) ? null : new ModelId(model.Trim());

            var result = await AwaitConversationRunCoreAsync(
                conv,
                watch,
                cleanThreadId,
                existingRunId: null,
                startSayAsync: async ct =>
                {
                    var sent = await chatWorkspace.SendMessage(
                        cleanThreadId,
                        text,
                        explicitModel,
                        attachments: null,
                        clientMessageId: clientMessageId,
                        replyToEntryId: null,
                        ct: ct).ConfigureAwait(false);
                    return sent.RunId;
                },
                timeoutSeconds,
                _logger,
                cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.McpChatTurnAwaitResult);
        }, _logger);

    internal static async Task<McpWorkAwaitResult> AwaitWorkCoreAsync(
        IWork work,
        ISignalWatch watch,
        string workId,
        int timeoutSeconds,
        bool stopOnBlocked,
        ILogger logger,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var clampedTimeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds));
        using var timeoutCts = new CancellationTokenSource(clampedTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var waitCt = linkedCts.Token;

        var events = Channel.CreateBounded<WorkChanged?>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        var subscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var pump = Task.Run(async () =>
        {
            try
            {
                await foreach (var sig in watch.On<WorkChanged>(work, () =>
                {
                    subscribed.TrySetResult();
                    return Task.CompletedTask;
                }, waitCt).ConfigureAwait(false))
                {
                    if (string.Equals(sig.WorkId, workId, StringComparison.Ordinal))
                    {
                        events.Writer.TryWrite(sig);
                    }
                }
            }
            catch (OperationCanceledException) when (waitCt.IsCancellationRequested)
            {
                subscribed.TrySetCanceled(waitCt);
            }
            catch (Exception ex)
            {
                Warn_watching_WorkChanged_signals_in_work(logger, ex);
                subscribed.TrySetException(ex);
                events.Writer.TryComplete(ex);
            }
        }, CancellationToken.None);

        static bool IsSettled(WorkSnapshot snap, bool haltOnBlocked)
            => snap.IsTerminal || (haltOnBlocked && snap.TypedPhase is WorkPhaseState.BlockedPhase);

        try
        {
            await subscribed.Task.WaitAsync(waitCt).ConfigureAwait(false);

            // Race-free post-subscribe inspection: if the work item already finished before watch opened, return immediately.
            events.Writer.TryWrite(null);

            await foreach (var _ in events.Reader.ReadAllAsync(waitCt).ConfigureAwait(false))
            {
                var snap = await work.Inspect(workId, waitCt).ConfigureAwait(false)
                    ?? throw new KeyNotFoundException($"Work item '{workId}' was not found.");
                if (IsSettled(snap, stopOnBlocked))
                {
                    sw.Stop();
                    return ToWorkResult(snap, settled: true, timedOut: false, sw.ElapsedMilliseconds);
                }
            }
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            sw.Stop();
            var latest = await work.Inspect(workId, ct).ConfigureAwait(false);
            if (latest is not null && IsSettled(latest, stopOnBlocked))
            {
                return ToWorkResult(latest, settled: true, timedOut: false, sw.ElapsedMilliseconds);
            }

            return latest is not null
                ? ToWorkResult(latest, settled: false, timedOut: true, sw.ElapsedMilliseconds)
                : new McpWorkAwaitResult(workId, "unknown", false, true, 0, 0, 0, "Timed out waiting for work item.", null, sw.ElapsedMilliseconds, null);
        }
        finally
        {
            await linkedCts.CancelAsync().ConfigureAwait(false);
            try { await pump.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        sw.Stop();
        var finalSnap = await work.Inspect(workId, ct).ConfigureAwait(false);
        return finalSnap is not null
            ? ToWorkResult(finalSnap, IsSettled(finalSnap, stopOnBlocked), timedOut: false, sw.ElapsedMilliseconds)
            : new McpWorkAwaitResult(workId, "unknown", false, false, 0, 0, 0, "Signal stream ended.", null, sw.ElapsedMilliseconds, null);
    }

    internal static async Task<McpChatTurnAwaitResult> AwaitConversationRunCoreAsync(
        IConversation conversation,
        ISignalWatch watch,
        string threadId,
        string? existingRunId,
        Func<CancellationToken, Task<string?>>? startSayAsync,
        int timeoutSeconds,
        ILogger logger,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var clampedTimeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds));
        using var timeoutCts = new CancellationTokenSource(clampedTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var waitCt = linkedCts.Token;

        var events = Channel.CreateBounded<ConversationChanged?>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        var subscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var pump = Task.Run(async () =>
        {
            try
            {
                await foreach (var sig in watch.On<ConversationChanged>(conversation, () =>
                {
                    subscribed.TrySetResult();
                    return Task.CompletedTask;
                }, waitCt).ConfigureAwait(false))
                {
                    events.Writer.TryWrite(sig);
                }
            }
            catch (OperationCanceledException) when (waitCt.IsCancellationRequested)
            {
                subscribed.TrySetCanceled(waitCt);
            }
            catch (Exception ex)
            {
                Warn_watching_ConversationChanged_signals(logger, ex);
                subscribed.TrySetException(ex);
                events.Writer.TryComplete(ex);
            }
        }, CancellationToken.None);

        string? runId = existingRunId;
        try
        {
            await subscribed.Task.WaitAsync(waitCt).ConfigureAwait(false);

            if (startSayAsync is not null)
            {
                runId = await startSayAsync(waitCt).ConfigureAwait(false);
            }

            if (string.IsNullOrWhiteSpace(runId))
            {
                var snapView = await conversation.Read().WaitAsync(waitCt).ConfigureAwait(false);
                sw.Stop();
                return new McpChatTurnAwaitResult(threadId, null, "no-run", true, false, string.Empty, null, [], null, snapView.Revision, sw.ElapsedMilliseconds);
            }

            // Queue initial post-subscribe check so an instant System-1 reflex reply that already finished never hangs!
            events.Writer.TryWrite(null);

            await foreach (var _ in events.Reader.ReadAllAsync(waitCt).ConfigureAwait(false))
            {
                var view = await conversation.Read().WaitAsync(waitCt).ConfigureAwait(false);
                if (TryProjectClosedRun(view, threadId, runId, sw.ElapsedMilliseconds, out var settledResult))
                {
                    sw.Stop();
                    return settledResult with { ElapsedMs = sw.ElapsedMilliseconds };
                }
            }
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            sw.Stop();
            var latest = await conversation.Read().WaitAsync(ct).ConfigureAwait(false);
            if (runId is not null && TryProjectClosedRun(latest, threadId, runId, sw.ElapsedMilliseconds, out var justClosed))
            {
                return justClosed;
            }

            var partialReply = latest.Active is { } active && active.RunId == runId ? active.Reply ?? string.Empty : string.Empty;
            var partialTools = runId is null ? [] : ExtractRunTools(latest, runId);
            return new McpChatTurnAwaitResult(
                threadId,
                runId,
                "running",
                Settled: false,
                TimedOut: true,
                partialReply,
                latest.Active?.Model?.Model,
                partialTools,
                $"Timed out after {clampedTimeout.TotalSeconds:0}s while run '{runId}' is still executing.",
                latest.Revision,
                sw.ElapsedMilliseconds);
        }
        finally
        {
            await linkedCts.CancelAsync().ConfigureAwait(false);
            try { await pump.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        sw.Stop();
        var finalView = await conversation.Read().WaitAsync(ct).ConfigureAwait(false);
        if (runId is not null && TryProjectClosedRun(finalView, threadId, runId, sw.ElapsedMilliseconds, out var finalClosed))
        {
            return finalClosed;
        }

        return new McpChatTurnAwaitResult(threadId, runId, "unknown", false, false, string.Empty, null, [], "Watch stream closed before run settled.", finalView.Revision, sw.ElapsedMilliseconds);
    }

    private static bool TryProjectClosedRun(
        ConversationView view,
        string threadId,
        string runId,
        long elapsedMs,
        out McpChatTurnAwaitResult result)
    {
        result = default!;
        if (view.Active is { } active && string.Equals(active.RunId, runId, StringComparison.Ordinal))
        {
            return false;
        }

        var replyEntryId = EntryIds.Reply(runId);
        var finalSaid = view.Entries.OfType<Said>().LastOrDefault(e => e.Id == replyEntryId);
        var closedRun = view.Runs.LastOrDefault(r => string.Equals(r.RunId, runId, StringComparison.Ordinal));
        if (finalSaid is null && closedRun is null)
        {
            return false;
        }

        var tools = ExtractRunTools(view, runId, closedRun);
        var replyText = finalSaid?.Text ?? closedRun?.Reply ?? string.Empty;
        var status = closedRun?.Status.ToString().ToLowerInvariant() ?? "completed";
        var modelId = finalSaid?.Model?.Value ?? closedRun?.Model?.Model;
        result = new McpChatTurnAwaitResult(
            threadId,
            runId,
            status,
            Settled: true,
            TimedOut: false,
            replyText,
            modelId,
            tools,
            closedRun?.Error,
            view.Revision,
            elapsedMs);
        return true;
    }

    private static string[] ExtractRunTools(ConversationView view, string runId, AgentRun? closedRun = null)
    {
        var fromEntries = view.Entries
            .Where(e => string.Equals(EntryIds.RunOf(e.Id), runId, StringComparison.Ordinal))
            .OfType<Called>()
            .Where(static c => !string.IsNullOrWhiteSpace(c.Tool))
            .Select(static c => c.Tool)
            .ToArray();
        if (fromEntries.Length > 0)
        {
            return fromEntries;
        }

        return closedRun?.ToolCalls is { Length: > 0 } tc
            ? tc.Where(static c => !string.IsNullOrWhiteSpace(c.Name)).Select(static c => c.Name).ToArray()
            : [];
    }

    private static McpWorkAwaitResult ToWorkResult(WorkSnapshot snap, bool settled, bool timedOut, long elapsedMs)
        => new(
            snap.WorkId,
            snap.Phase,
            settled,
            timedOut,
            snap.Done,
            snap.Total,
            snap.Cursor,
            snap.Error,
            snap.BlockedPrompt,
            elapsedMs,
            snap);

    private static async Task<IConversation> ResolveConversationProxyAsync(
        INeuronProxies brain,
        BrainId ownBrain,
        string cleanThreadId,
        CancellationToken ct)
    {
        var dir = brain.Get<IThreadDirectory>(new NeuronId(ownBrain, Threads.Type, IThreadDirectory.DefaultKey));
        var entry = await dir.Get(cleanThreadId).WaitAsync(ct).ConfigureAwait(false);
        var convId = entry?.Thread is { } t
            ? t
            : (ThreadRef.TryParse(cleanThreadId, out var parsed) ? parsed.ToNeuronId() : ThreadRef.Local(ownBrain, cleanThreadId).ToNeuronId());
        return brain.Get<IConversation>(convId);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "watching WorkChanged signals in work_await")]
    private static partial void Warn_watching_WorkChanged_signals_in_work(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "watching ConversationChanged signals in chat_wait_turn")]
    private static partial void Warn_watching_ConversationChanged_signals(ILogger logger, Exception exception);
}
