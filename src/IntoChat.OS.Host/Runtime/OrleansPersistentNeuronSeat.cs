using System.Collections.Concurrent;
using System.Text;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Persistence;

namespace IntoChat.OS.Host.Runtime;

public sealed class InMemoryNeuronStateStore
{
    private readonly ConcurrentDictionary<NeuronId, string> _states = new();

    public string? Read(NeuronId id) => _states.TryGetValue(id, out var json) ? json : null;

    public void Write(NeuronId id, string json) => _states[id] = json;

    public void Clear(NeuronId id) => _states.TryRemove(id, out _);
}

internal sealed class OrleansPersistentNeuronSeat(
    NeuronId id,
    IServiceProvider services,
    IGrainFactory? grainFactory,
    InMemoryNeuronStateStore fallbackStore,
    Action<Signal> onSignalPublished) : INeuronSeat
{
    public IServiceProvider Services => services;

    public async Task<TState?> Load<TState>() where TState : class
    {
        string? json;
        if (grainFactory is not null)
        {
            using var _ = EnsureCallerScope();
            var grain = grainFactory.GetGrain<INeuronPersistentStateGrain>(id.ToString());
            var envelope = await grain.ReadAsync();
            json = envelope?.JsonPayload;
        }
        else
        {
            json = fallbackStore.Read(id);
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        var utf8 = Encoding.UTF8.GetBytes(json);
        return RuntimeProtocol.Deserialize(utf8, typeof(TState)) as TState;
    }

    public async Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(signals);

        var utf8 = RuntimeProtocol.SerializeToUtf8Bytes(next, typeof(TState));
        var json = Encoding.UTF8.GetString(utf8);

        if (grainFactory is not null)
        {
            using var _ = EnsureCallerScope();
            var grain = grainFactory.GetGrain<INeuronPersistentStateGrain>(id.ToString());
            var envelope = new PersistedNeuronStateEnvelope
            {
                JsonPayload = json,
                StateTypeName = typeof(TState).FullName,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };
            await grain.WriteAsync(envelope);
        }
        else
        {
            fallbackStore.Write(id, json);
        }

        for (var i = 0; i < signals.Count; i++)
        {
            onSignalPublished(signals[i]);
        }
    }

    public async Task Clear()
    {
        if (grainFactory is not null)
        {
            using var _ = EnsureCallerScope();
            var grain = grainFactory.GetGrain<INeuronPersistentStateGrain>(id.ToString());
            await grain.ClearAsync();
        }
        else
        {
            fallbackStore.Clear(id);
        }
    }

    private IDisposable? EnsureCallerScope()
        => OrleansCallerAmbient.Instance.Current is null
            ? OrleansCallerAmbient.Instance.Enter(DigitalBrain.Access.Caller.OfKernel(id.Brain, id))
            : null;
}
