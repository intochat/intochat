namespace IntoChat.OS.Modules.AI;

internal abstract class AiNeuron<TState> : DigitalBrain.Neurons.Neuron<TState> where TState : class, new()
{
    protected TState Snapshot => State;

    protected string FullKey => $"{Id.Brain.Value}/{Id.Key}";
}

internal abstract class StatelessAiNeuron : DigitalBrain.Neurons.Neuron
{
    protected string FullKey => $"{Id.Brain.Value}/{Id.Key}";
}
