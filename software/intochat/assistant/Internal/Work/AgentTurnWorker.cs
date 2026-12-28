using System.Collections.Concurrent;
using System.Threading.Channels;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Memory;
using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans;

namespace IntoChat.Software.Assistant.Internal.Work;

internal sealed record AgentTurnWorkItem(
    BrainId Brain,
    AgentTurnRequested Request,
    ChatTurnMessage[] History,
    Caller? Caller = null);

internal sealed class AgentTurnWorkQueue
{
    private readonly Channel<AgentTurnWorkItem> _channel = Channel.CreateBounded<AgentTurnWorkItem>(
        new BoundedChannelOptions(128)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false,
        });

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeByKey = new(StringComparer.Ordinal);

    public ChannelWriter<AgentTurnWorkItem> Writer => _channel.Writer;
    public ChannelReader<AgentTurnWorkItem> Reader => _channel.Reader;

    public static string ConversationKey(BrainId brain, string conversationId)
        => $"{brain.Value}:{conversationId}";

    public static string RunKey(BrainId brain, string runId)
        => $"{brain.Value}:run:{runId}";

    public CancellationTokenSource RegisterActive(BrainId brain, string conversationId, string? runId, CancellationToken hostStoppingToken)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(hostStoppingToken);
        _activeByKey[ConversationKey(brain, conversationId)] = cts;
        if (!string.IsNullOrWhiteSpace(runId))
        {
            _activeByKey[RunKey(brain, runId)] = cts;
        }

        return cts;
    }

    public void BindRunId(BrainId brain, string runId, CancellationTokenSource cts)
    {
        if (!string.IsNullOrWhiteSpace(runId))
        {
            _activeByKey[RunKey(brain, runId)] = cts;
        }
    }

    public void UnregisterActive(BrainId brain, string conversationId, string? runId, CancellationTokenSource cts, string? boundRunId = null)
    {
        _activeByKey.TryRemove(new KeyValuePair<string, CancellationTokenSource>(ConversationKey(brain, conversationId), cts));
        if (!string.IsNullOrWhiteSpace(runId))
        {
            _activeByKey.TryRemove(new KeyValuePair<string, CancellationTokenSource>(RunKey(brain, runId), cts));
        }

        if (!string.IsNullOrWhiteSpace(boundRunId))
        {
            _activeByKey.TryRemove(new KeyValuePair<string, CancellationTokenSource>(RunKey(brain, boundRunId), cts));
        }

        cts.Dispose();
    }

    public bool TryCancel(BrainId brain, string conversationId, string? runId)
    {
        var cancelled = false;
        if (!string.IsNullOrWhiteSpace(runId) && _activeByKey.TryRemove(RunKey(brain, runId), out var byRun))
        {
            CancelSafe(byRun);
            cancelled = true;
        }

        if (!string.IsNullOrWhiteSpace(conversationId) && _activeByKey.TryRemove(ConversationKey(brain, conversationId), out var byConv))
        {
            CancelSafe(byConv);
            cancelled = true;
        }

        return cancelled;
    }

    private static void CancelSafe(CancellationTokenSource cts)
    {
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }
}

/// <summary>
/// Host-level Data Plane worker for long-running LLM agent turns (zero <c>[ResponseTimeout]</c> hacks
/// and immediate &lt;1 ms <c>CancelTurnAsync</c> preemption without waiting on non-reentrant grain turns).
/// </summary>
internal sealed class AgentTurnWorker(
    AgentTurnWorkQueue queue,
    TurnPipeline pipeline,
    IGrainFactory grains,
    INeuronProxies? neuronProxies = null,
    ILogger<AgentTurnWorker>? logger = null,
    IOptions<AssistantOptions>? options = null) : BackgroundService
{
    private readonly SemaphoreSlim _concurrencyGate = new(Math.Max(1, options?.Value.MaxConcurrentRequests ?? 8));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in queue.Reader.ReadAllAsync(stoppingToken))
        {
            await _concurrencyGate.WaitAsync(stoppingToken);
            _ = Task.Run(async () =>
            {
                try { await ExecuteTurnAsync(item, stoppingToken); }
                finally { _concurrencyGate.Release(); }
            }, CancellationToken.None);
        }
    }

    private async Task ExecuteTurnAsync(AgentTurnWorkItem item, CancellationToken stoppingToken)
    {
        using var callerScope = OrleansCallerAmbient.Instance.Enter(item.Caller ?? Caller.OfKernel(item.Brain));
        var req = item.Request;
        var cts = queue.RegisterActive(item.Brain, req.ConversationId, req.UserEntryId, stoppingToken);
        string? boundRunId = null;
        try
        {
            var gateId = new NeuronId(item.Brain, IDecisionGate.TypeName, IDecisionGate.DefaultKey);
            var memId = new NeuronId(item.Brain, IMemory.TypeName, IMemory.DefaultKey);
            var regId = new NeuronId(item.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey);
            var sink = req.ReplySink is { } sinkId
                ? (neuronProxies is not null ? neuronProxies.Get<IAgentTurnSink>(sinkId) : grains.GetGrain<IAgentTurnSink>(sinkId.ToString()))
                : null;

            _ = await pipeline.ExecuteTurnAsync(
                item.Brain,
                () => neuronProxies is not null ? neuronProxies.Get<IDecisionGate>(gateId) : grains.GetGrain<IDecisionGate>(gateId.ToString()),
                () => neuronProxies is not null ? neuronProxies.Get<IMemory>(memId) : grains.GetGrain<IMemory>(memId.ToString()),
                req,
                item.History,
                sink,
                onReplyStarted: runId =>
                {
                    if (!string.IsNullOrWhiteSpace(runId))
                    {
                        boundRunId = runId;
                        queue.BindRunId(item.Brain, runId, cts);
                    }
                },
                getModels: () => neuronProxies is not null ? neuronProxies.Get<IModelRegistry>(regId) : grains.GetGrain<IModelRegistry>(regId.ToString()),
                ct: cts.Token);
        }
        catch (OperationCanceledException)
        {
            logger?.LogInformation("Agent turn cancelled for conversation '{ConversationId}'.", req.ConversationId);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger?.LogWarning(ex, "AgentTurnWorker turn execution failed for conversation '{ConversationId}'.", req.ConversationId);
        }
        finally
        {
            queue.UnregisterActive(item.Brain, req.ConversationId, req.UserEntryId, cts, boundRunId);
        }
    }
}
