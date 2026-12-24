using System.Collections.Concurrent;
using System.Diagnostics;
using DigitalBrain.Engine;

namespace IntoChat.Host.Runtime;

public sealed class HostWireRegistry
{
    public const int MaxHopDepth = 16;
    private const string ActiveTurnRequestContextKey = "IntoChat.HostWire.ActiveTurn";

    private sealed class DispatchChainNode(long id, DispatchChainNode? parent)
    {
        public long Id { get; } = id;
        public DispatchChainNode? Parent { get; } = parent;
    }

    private sealed class BrainDrainState
    {
        public readonly ConcurrentDictionary<long, Task> InFlight = new();
    }

    private sealed class TurnScope(int previousDepth, object? previousRequestContext) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                s_turnDepth.Value = previousDepth;
                if (previousRequestContext is not null)
                {
                    HostAmbientContext.Store.Set(ActiveTurnRequestContextKey, previousRequestContext);
                }
                else
                {
                    HostAmbientContext.Store.Remove(ActiveTurnRequestContextKey);
                }
            }
        }
    }

    private static readonly AsyncLocal<int> s_turnDepth = new();
    private static readonly AsyncLocal<DispatchChainNode?> s_dispatchChain = new();

    public static bool IsInActiveTurn =>
        s_turnDepth.Value > 0
        || HostAmbientContext.Store.Get(ActiveTurnRequestContextKey) is true;

    public static IDisposable EnterTurn()
    {
        var previousDepth = s_turnDepth.Value;
        var previousRc = HostAmbientContext.Store.Get(ActiveTurnRequestContextKey);
        s_turnDepth.Value = previousDepth + 1;
        HostAmbientContext.Store.Set(ActiveTurnRequestContextKey, true);
        return new TurnScope(previousDepth, previousRc);
    }

    public static string NameOfSignalType(Type signalType)
    {
        ArgumentNullException.ThrowIfNull(signalType);
        return (signalType.FullName ?? signalType.Name).Replace('+', '.');
    }

    private readonly ConcurrentDictionary<BrainId, ConcurrentDictionary<string, WireEntry>> _byBrain = new();
    private readonly ConcurrentDictionary<BrainId, BrainDrainState> _drainByBrain = new();
    private long _nextDispatchId;

    public void EnqueueDispatch(Func<Task> dispatch) => EnqueueDispatch(default, dispatch);

    public void EnqueueDispatch(BrainId brain, Func<Task> dispatch)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        var state = _drainByBrain.GetOrAdd(brain, static _ => new BrainDrainState());
        var id = Interlocked.Increment(ref _nextDispatchId);
        var parentChain = s_dispatchChain.Value;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        state.InFlight[id] = completion.Task;

        _ = Task.Run(async () =>
        {
            s_turnDepth.Value = 0;
            HostAmbientContext.Store.Remove(ActiveTurnRequestContextKey);
            s_dispatchChain.Value = new DispatchChainNode(id, parentChain);
            try
            {
                await dispatch().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Wire reactions are decoupled from the emitting RPC; keep drain accounting balanced.
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[HostWireRegistry] Wire reaction dispatch failed for brain '{brain}': {ex}");
            }
            finally
            {
                state.InFlight.TryRemove(id, out _);
                s_dispatchChain.Value = parentChain;
                completion.TrySetResult();
            }
        });
    }

    public Task DrainBrainAsync(BrainId brain, CancellationToken cancellationToken = default)
    {
        if (!_drainByBrain.TryGetValue(brain, out var state) || state.InFlight.IsEmpty)
        {
            return Task.CompletedTask;
        }

        return DrainStatesAsync([state], cancellationToken);
    }

    public Task DrainAllAsync(CancellationToken cancellationToken = default)
    {
        if (_drainByBrain.IsEmpty)
        {
            return Task.CompletedTask;
        }

        return DrainStatesAsync([.. _drainByBrain.Values], cancellationToken);
    }

    private static async Task DrainStatesAsync(BrainDrainState[] states, CancellationToken cancellationToken)
    {
        while (true)
        {
            List<Task>? pending = null;
            var activeChain = s_dispatchChain.Value;
            for (var s = 0; s < states.Length; s++)
            {
                foreach (var (id, task) in states[s].InFlight)
                {
                    if (!task.IsCompleted && !IsInDispatchChain(activeChain, id))
                    {
                        pending ??= [];
                        pending.Add(task);
                    }
                }
            }

            if (pending is null)
            {
                return;
            }

            var batch = pending.Count == 1 ? pending[0] : Task.WhenAll(pending);
            if (cancellationToken.CanBeCanceled)
            {
                await batch.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await batch.ConfigureAwait(false);
            }
        }
    }

    private static bool IsInDispatchChain(DispatchChainNode? node, long id)
    {
        for (; node is not null; node = node.Parent)
        {
            if (node.Id == id)
            {
                return true;
            }
        }

        return false;
    }

    public void Upsert(BrainId brain, string wireId, NeuronTarget source, string signalName, NeuronId target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wireId);
        ArgumentException.ThrowIfNullOrWhiteSpace(signalName);
        var entries = _byBrain.GetOrAdd(brain, static _ => new ConcurrentDictionary<string, WireEntry>(StringComparer.Ordinal));
        entries[wireId] = new WireEntry(wireId, source, signalName, target);
    }

    public IReadOnlyList<string> RemoveByTarget(BrainId brain, NeuronId target, Func<string, bool>? wireIdPredicate = null)
    {
        if (!_byBrain.TryGetValue(brain, out var entries)) { return []; }
        var removed = new List<string>();
        foreach (var (id, entry) in entries)
        {
            if (entry.Target == target && (wireIdPredicate is null || wireIdPredicate(id)) && entries.TryRemove(id, out _))
            {
                removed.Add(id);
            }
        }

        return removed;
    }

    public IReadOnlyList<NeuronId> Match(BrainId brain, NeuronId source, Signal signal)
    {
        if (!_byBrain.TryGetValue(brain, out var entries) || entries.IsEmpty) { return []; }
        var signalName = SignalName.Of(signal);
        List<NeuronId>? matched = null;
        foreach (var entry in entries.Values)
        {
            if (entry.Source.Matches(source) && string.Equals(entry.SignalName, signalName, StringComparison.Ordinal))
            {
                matched ??= [];
                if (!matched.Contains(entry.Target))
                {
                    matched.Add(entry.Target);
                }
            }
        }

        return matched is null ? [] : matched;
    }

    internal readonly record struct WireEntry(string Id, NeuronTarget Source, string SignalName, NeuronId Target);
}
