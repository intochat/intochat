namespace DigitalBrain;

public static class NeuronProxies
{
    private static class Slot<T> where T : class
    {
        public static Func<IBrain, NeuronId, T>? Factory;
    }

    public static void Register<T>(Func<IBrain, NeuronId, T> factory) where T : class
        => Slot<T>.Factory = factory ?? throw new ArgumentNullException(nameof(factory));

    public static T Create<T>(IBrain brain, NeuronId id) where T : class
    {
        ArgumentNullException.ThrowIfNull(brain);
        var factory = Slot<T>.Factory
            ?? throw new InvalidOperationException($"No proxy factory is registered for '{typeof(T).FullName}'.");
        return factory(brain, id);
    }
}
