using DigitalBrain.Neurons;

namespace DigitalBrain.Testing;

public static class NeuronHarness
{
    public static async Task<NeuronHarness<TNeuron>> Create<TNeuron>(NeuronId id, CancellationToken cancellationToken = default)
        where TNeuron : Neuron, new()
    {
        var neuron = new TNeuron();
        var context = new FakeNeuronContext(id);
        NeuronAttachment.Attach(neuron, context);
        context.Reminders.Target = neuron;
        var harness = new NeuronHarness<TNeuron>(neuron, context);
        await NeuronAttachment.Activate(neuron, cancellationToken).ConfigureAwait(false);
        return harness;
    }
}

public sealed class NeuronHarness<TNeuron> where TNeuron : Neuron
{
    internal NeuronHarness(TNeuron neuron, FakeNeuronContext context)
    {
        Neuron = neuron;
        Context = context;
    }

    public TNeuron Neuron { get; }

    public FakeNeuronContext Context { get; }

    public Task Deactivate(DeactivationCause cause = DeactivationCause.Requested, CancellationToken cancellationToken = default)
        => NeuronAttachment.Deactivate(Neuron, cause, cancellationToken);

    public TSignal AssertPublished<TSignal>(Func<TSignal, bool>? predicate = null) where TSignal : Signal
    {
        var match = Context.Published.OfType<TSignal>().FirstOrDefault(signal => predicate?.Invoke(signal) ?? true);
        return match ?? throw new NeuronAssertionException(
            $"No published {typeof(TSignal).Name} matched. Published: [{string.Join(", ", Context.Published)}]");
    }

    public void AssertNothingPublished()
    {
        if (Context.Published.Count > 0)
        {
            throw new NeuronAssertionException($"Expected no signals. Published: [{string.Join(", ", Context.Published)}]");
        }
    }
}

public sealed class NeuronAssertionException : Exception
{
    public NeuronAssertionException()
    {
    }

    public NeuronAssertionException(string message) : base(message)
    {
    }

    public NeuronAssertionException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
