using IntoChat.Software.UI.Contracts;
using IntoChat.Software.UI.Internal;
using IntoChat.Sdk.UI;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace IntoChat.Software.UI.Internal;

internal abstract class UiNeuron<TState> : Neuron<TState> where TState : class, new()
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
