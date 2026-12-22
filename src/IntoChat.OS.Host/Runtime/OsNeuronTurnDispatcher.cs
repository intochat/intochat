using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Host.Runtime;

public sealed class OsNeuronTurnDispatcher : INeuronTurnDispatcher
{
    private static readonly ConditionalWeakTable<Neuron, OrleansHostNeuronContext> Contexts = new();

    internal static void RegisterContext(Neuron neuron, OrleansHostNeuronContext context)
        => Contexts.AddOrUpdate(neuron, context);

    public async IAsyncEnumerable<Signal> ProcessAsync(
        Neuron neuron,
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        _ = Contexts.TryGetValue(neuron, out var context);

        for (var i = 0; i < signals.Length; i++)
        {
            var incoming = signals.Span[i];
            if (incoming is null) { continue; }

            context?.BeginTurn();
            OsNeuronRpcReplySignal? reply = null;
            Signal[] emitted;

            try
            {
                if (incoming is OsNeuronRpcInvokeSignal rpc)
                {
                    reply = await OsNeuronMethodInvoker.InvokeRpcAsync(neuron, rpc, ct);
                }
                else
                {
                    await OsNeuronMethodInvoker.InvokeReactionsAsync(neuron, incoming, ct);
                }

                if (context is not null)
                {
                    await context.FlushDeferredAsync();
                }
            }
            finally
            {
                emitted = context?.EndTurnAndDrainEmitted() ?? [];
            }

            for (var j = 0; j < emitted.Length; j++)
            {
                yield return emitted[j];
            }

            if (reply is not null)
            {
                yield return reply;
            }
        }
    }
}

internal sealed class OsHostedNeuron(
    Neuron inner,
    INeuronTurnDispatcher dispatcher) : INeuron
{
    public NeuronId Id => ((INeuron)inner).Id;

    public async ValueTask OnActivatedAsync(CancellationToken ct = default)
        => await NeuronAttachment.Activate(inner, ct);

    public ValueTask OnDeactivatedAsync(CancellationToken ct = default)
        => new(NeuronAttachment.Deactivate(inner, DeactivationCause.Shutdown, ct));

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => dispatcher.ProcessAsync(inner, signals, ct);
}
