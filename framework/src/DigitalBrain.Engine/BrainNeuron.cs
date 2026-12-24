using System.Runtime.CompilerServices;

namespace DigitalBrain.Engine;

public sealed class BrainNeuron : ILocalNeuron
{
    public BrainNeuron(NeuronId id, Brain region)
    {
        if (id.IsEmpty) { throw new ArgumentException("BrainNeuron requires a valid NeuronId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(region);
        Id = id;
        Region = region;
    }

    public NeuronId Id { get; }
    public Brain Region { get; }

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            var input = signals.Span[i];
            if (input is null) { continue; }
            await foreach (var impulse in Region.PropagateAsync(input, ct))
            {
                if (impulse.Source is not null)
                {
                    yield return impulse.Signal;
                }
            }
        }
    }
}
