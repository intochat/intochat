namespace IntoChat.OS.Modules.Flutter;

internal abstract class UiNeuron<TState> : IntoChat.OS.Neurons.Neuron<TState> where TState : class, new()
{
    protected TState Snapshot => State;
    protected string FullKey => $"{Id.Brain.Value}/{Id.Key}";
}
