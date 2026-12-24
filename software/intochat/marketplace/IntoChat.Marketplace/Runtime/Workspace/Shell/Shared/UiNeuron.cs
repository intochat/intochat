using Orleans.Runtime;

namespace IntoChat.UI.Protocol;

public abstract class UiNeuron<TState> : IntoChat.UI.AggregateGrainBase<TState> where TState : class, new()
{
    protected UiNeuron(IPersistentState<TState> state) : base(state) { }
    protected UiNeuron() { }

    protected TState Snapshot => State;
    protected string FullKey => $"{Id.Brain.Value}/{Id.Key}";
}
