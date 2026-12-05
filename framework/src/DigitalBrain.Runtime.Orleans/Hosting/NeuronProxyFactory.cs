using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Hosting;

/// <summary>
/// Creates typed <see cref="NeuronProxy"/> instances for local and offered targets on behalf of a hosted neuron.
/// </summary>
internal sealed class NeuronProxyFactory(
    NeuronId callerId,
    Type callerClass,
    IGrainFactory grains,
    NeuronTypeRegistry types,
    IBrainTransport? transport,
    IBrainActivityTap? activityTap,
    TimeProvider time)
{
    public T CreateLocal<T>(NeuronId target) where T : class
    {
        if (target.Brain != callerId.Brain)
        {
            throw new ArgumentException($"Neuron {target} belongs to another brain than {callerId}.", nameof(target));
        }

        return NeuronProxy.Create<T>(
            target,
            new OrleansInvocationSink(
                grains,
                types,
                callerId,
                Access.OrleansCallerAmbient.Instance,
                callerClass: callerClass,
                activityTap: activityTap,
                time: time));
    }

    public T Create<T>(BindingTarget target) where T : class => target switch
    {
        BindingTarget.Local local => CreateLocal<T>(local.Neuron),
        BindingTarget.Offered offered => NeuronProxy.Create<T>(
            offered.Neuron,
            new OrleansInvocationSink(
                grains,
                types,
                callerId,
                Access.OrleansCallerAmbient.Instance,
                callerClass: callerClass,
                transport: transport,
                activityTap: activityTap,
                time: time)),
        _ => throw new NotSupportedException($"Binding target {target.GetType().Name} is not supported by this context."),
    };
}
