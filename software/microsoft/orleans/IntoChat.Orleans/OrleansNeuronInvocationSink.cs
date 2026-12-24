using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Runtime.Orleans.Neurons;
using IntoChat.Host.Persistence;
using IntoChat.Host.Runtime;
using IntoChat.Invocation;

namespace IntoChat.Host.Orleans;

internal sealed class OrleansNeuronInvocationSink(
    IServiceProvider services,
    IGrainFactory? grainFactory = null) : IInvocationSink
{
    public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        cancellationToken.ThrowIfCancellationRequested();

        if (services.GetService<IntoChat.Access.ICallerAmbient>()?.Current is not { RemoteVerified: true }
            && services.GetService<IBrainTransport>() is { } transport
            && transport.IsRemote(target.Brain))
        {
            return await transport.InvokeRemoteAsync(target, call, cancellationToken).ConfigureAwait(false);
        }

        if (grainFactory is not null)
        {
            var grain = grainFactory.GetGrain<INeuronActivationGrain>(target.ToString());
            var stateGrain = grainFactory.GetGrain<INeuronPersistentStateGrain>(target.ToString());
            _ = grain;
            _ = stateGrain;
        }

        var handler = services.GetService<IOrleansNeuronInvoker>();
        if (handler is not null)
        {
            return await handler.InvokeAsync(target, call, cancellationToken);
        }

        throw new NotSupportedException(
            $"No {nameof(IOrleansNeuronInvoker)} is registered to execute '{call.Contract}.{call.Method}' on '{target}'.");
    }

    public Task Post(NeuronId target, RuntimeInvocation call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (services.GetService<IBrainTransport>() is { } transport && transport.IsRemote(target.Brain))
        {
            return transport.PostRemoteAsync(target, call);
        }

        return Invoke(target, call, CancellationToken.None);
    }

    public async IAsyncEnumerable<JsonElement> Stream(
        NeuronId target,
        RuntimeInvocation call,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (services.GetService<IOrleansNeuronInvoker>() is IOrleansNeuronStreamInvoker streamInvoker)
        {
            await foreach (var item in streamInvoker.StreamAsync(target, call, cancellationToken))
            {
                yield return item;
            }

            yield break;
        }

        var result = await Invoke(target, call, cancellationToken);
        if (result is { } element)
        {
            yield return element;
        }
    }
}
