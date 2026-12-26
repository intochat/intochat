using System.Runtime.CompilerServices;
using DigitalBrain.Engine;
using IntoChat.Sdk.Identity;
using IntoChat.Signals.Watch;

namespace Microsoft.Software.Orleans;

internal sealed class OrleansBrainProvider(ISignalStream? signalStream = null) : IIntoChatOSBrains
{
    public ISignalWatch Open(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        return new StreamSignalWatch(new BrainId(brainId), signalStream);
    }

    private sealed class StreamSignalWatch(BrainId brainId, ISignalStream? signalStream) : ISignalWatch
    {
        public async IAsyncEnumerable<T> On<T>(
            object neuron,
            Func<Task> onSubscribed,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
            where T : Signal
        {
            ArgumentNullException.ThrowIfNull(neuron);
            ArgumentNullException.ThrowIfNull(onSubscribed);

            if (signalStream is null)
            {
                await onSubscribed().ConfigureAwait(false);
                yield break;
            }

            var source = ResolveTarget(neuron);
            var enumerator = signalStream
                .SubscribeAsync<T>(brainId, source, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);
            try
            {
                var next = enumerator.MoveNextAsync();
                await onSubscribed().ConfigureAwait(false);
                while (await next.ConfigureAwait(false))
                {
                    yield return enumerator.Current.Signal;
                    next = enumerator.MoveNextAsync();
                }
            }
            finally
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }
        }

        private static NeuronTarget ResolveTarget(object neuron) => neuron switch
        {
            NeuronTarget target => target,
            NeuronId id when !id.IsEmpty => id,
            _ => NeuronTarget.All,
        };
    }
}
