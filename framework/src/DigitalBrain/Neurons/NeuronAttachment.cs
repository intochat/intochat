using DigitalBrain.Modules;
using DigitalBrain.Kernel;

namespace DigitalBrain.Neurons;

public static class NeuronAttachment
{
    public static void Attach(Neuron neuron, INeuronContext context)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        neuron.Attach(context);
    }

    public static async Task Activate(Neuron neuron, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        await neuron.Load().ConfigureAwait(true);
        await neuron.Activate(cancellationToken).ConfigureAwait(true);
    }

    public static Task Deactivate(Neuron neuron, DeactivationCause cause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        return neuron.Deactivate(cause, cancellationToken);
    }

    public static Task Remind(Neuron neuron, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return neuron.Remind(name, cancellationToken);
    }

    public static Task Admit(Neuron source, NeuronId subscriber, IReadOnlyList<Type> signals)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(signals);
        return source.Admit(new SynapseRequest(subscriber, signals));
    }

    public static Task Admit(Neuron source, SynapseRequest request)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Signals);
        return source.Admit(request);
    }
}
