namespace IntoChat.Modules.Flutter;

internal abstract class UiNeuron<TState> : IntoChat.Neurons.Neuron<TState> where TState : class, new()
{
    protected TState Snapshot => State;
    protected string FullKey => $"{Id.Brain.Value}/{Id.Key}";
}
