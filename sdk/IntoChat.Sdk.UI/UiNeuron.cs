using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace IntoChat.Sdk.UI;

public abstract class UiNeuron<TState> : Neuron<TState> where TState : class, new()
{
    protected UiNeuron(IPersistentState<TState> state) : base(state) { }
    protected UiNeuron() { }

    protected TState Snapshot => State;
    protected string FullKey => $"{Id.Brain.Value}/{Id.Key}";

    protected new T Get<T>(NeuronId id) where T : class
    {
        if (ContractGrainBridge.TryResolve(Services, typeof(T), id, out var resolved) && resolved is T typed)
        {
            return typed;
        }

        return Services.GetRequiredService<INeuronProxies>().Get<T>(id);
    }
}
