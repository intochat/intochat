using System.Reflection;
using DigitalBrain.Engine;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Testing;

public sealed class TestHostBrain : IBrain, IBrainContractBridge
{
    private readonly TestHost _os;
    private readonly Brain _engine;

    internal TestHostBrain(TestHost os, BrainId id, Brain engine)
    {
        _os = os;
        Id = id;
        _engine = engine;
    }

    public BrainId Id { get; }

    public Brain Engine => _engine;

    public T Get<T>() where T : class
    {
        var type = typeof(T);
        if (!type.IsInterface) { throw new InvalidOperationException($"{type.Name} is not an interface."); }
        if (DefaultNeuronKeyAttribute.Of(type) is { } key) { return Get<T>(key); }
        if (DefaultNeuronTypeAttribute.Of(type) is not null || type.GetCustomAttribute<NeuronAliasAttribute>(inherit: false) is not null)
        {
            return Get<T>("default");
        }

        throw new InvalidOperationException($"{type.Name} declares no [DefaultNeuronKey] or [DefaultNeuronType]; pass its key.");
    }

    public T Get<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var contract = typeof(T);
        var expectedType = DefaultNeuronTypeAttribute.Of(contract) ?? NeuronProxy.ContractName(contract);
        if (NeuronId.TryParse(key, out var parsed) && parsed.Brain == Id && string.Equals(parsed.Type, expectedType, StringComparison.Ordinal))
        {
            return Get<T>(parsed);
        }

        var prefix = Id.Value + "/";
        var relative = key.StartsWith(prefix, StringComparison.Ordinal) && key.Length > prefix.Length ? key[prefix.Length..] : key;
        return Get<T>(new NeuronId(Id, expectedType, relative));
    }

    public T Get<T>(NeuronId id) where T : class
    {
        if (id.Brain != Id)
        {
            throw new ArgumentException($"Neuron '{id}' belongs to brain '{id.Brain}', not '{Id}'.", nameof(id));
        }

        EnsureWired();
        return _os.Proxies.Get<T>(id);
    }

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => _engine.GetSynapsesAsync(ct);

    public ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
        => _engine.MountAsync(neuron, ct);

    public ValueTask UnmountAsync(NeuronId neuronId, CancellationToken ct = default)
        => _engine.UnmountAsync(neuronId, ct);

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
        => _engine.ConnectAsync(synapse, ct);

    public ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
        => _engine.DisconnectAsync(synapseId, ct);

    public ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
    {
        EnsureWired();
        return _engine.SendAsync(signal, ct);
    }

    public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal signal, CancellationToken ct = default) where TReply : Signal
    {
        EnsureWired();
        return _engine.AskAsync<TReply>(signal, ct);
    }

    public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, CancellationToken ct = default)
    {
        EnsureWired();
        return _engine.PropagateAsync(signal, ct);
    }

    internal void EnsureWired()
        => _os.Services.GetService<IntoChat.Host.Runtime.DefaultBrainTopologyInitializer>()?.EnsureInMemoryWired(_engine, _os.Runtime);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal
        => _engine.On<TSignal>(ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget target, CancellationToken ct = default) where TSignal : Signal
        => _engine.On<TSignal>(target, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(INeuron neuron, CancellationToken ct = default) where TSignal : Signal
        => _engine.On<TSignal>(neuron, ct);

    public ValueTask LearnAsync(CauseId causeId, Outcome outcome, CancellationToken ct = default)
        => _engine.LearnAsync(causeId, outcome, ct);

    public ValueTask DisposeAsync() => _engine.DisposeAsync();
}
