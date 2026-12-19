namespace DigitalBrain.Neurons;

internal interface INeuronSeat
{
    Task<TState?> Load<TState>() where TState : class;

    Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class;

    Task Clear();

    IServiceProvider Services { get; }
}
