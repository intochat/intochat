namespace DigitalBrain.Neurons;

/// <summary>
/// Test/diagnostic hook that observes neuron activations within an async flow without requiring
/// individual neuron subclasses to report their own activation.
/// </summary>
public static class NeuronActivationScope
{
    private static readonly AsyncLocal<Action<Neuron>?> Observer = new();

    public static IDisposable Capture(Action<Neuron> onActivated)
    {
        ArgumentNullException.ThrowIfNull(onActivated);
        var previous = Observer.Value;
        Observer.Value = onActivated;
        return new Reset(previous);
    }

    internal static void Notify(Neuron neuron) => Observer.Value?.Invoke(neuron);

    private sealed class Reset(Action<Neuron>? previous) : IDisposable
    {
        public void Dispose() => Observer.Value = previous;
    }
}
