using System.Runtime.CompilerServices;
using IntoChat.Neurons;

namespace IntoChat.Host.Runtime;

public sealed class OsNeuronTurnDispatcher : INeuronTurnDispatcher
{
    private static readonly ConditionalWeakTable<Neuron, OrleansHostNeuronContext> Contexts = new();

    internal static void RegisterContext(Neuron neuron, OrleansHostNeuronContext context)
        => Contexts.AddOrUpdate(neuron, context);

    internal static OrleansHostNeuronContext? TryGetContext(Neuron neuron)
        => Contexts.TryGetValue(neuron, out var context) ? context : null;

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
                using (HostWireRegistry.EnterTurn())
                {
                    if (incoming is OsNeuronRpcInvokeSignal rpc)
                    {
                        reply = await OsNeuronMethodInvoker.InvokeRpcAsync(neuron, rpc, context?.Services, ct);
                    }
                    else if (incoming is OsNeuronReminderSignal reminder)
                    {
                        await NeuronAttachment.Remind(neuron, reminder.Name, ct);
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

    public async ValueTask OnDeactivatedAsync(CancellationToken ct = default)
    {
        OsNeuronTurnDispatcher.TryGetContext(inner)?.Dispose();
        await NeuronAttachment.Deactivate(inner, DeactivationCause.Shutdown, ct);
    }

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => dispatcher.ProcessAsync(inner, signals, ct);
}
