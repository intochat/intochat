using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Markdraw;

public sealed record DiagramNodeAdded(string CanvasId, string NodeId, string Label) : Signal;

public sealed record DiagramCanvasRendered(string CanvasId, int NodeCount) : Signal;

public sealed class MarkdrawAppNeuron(NeuronId id) : INeuron
{
    private readonly Dictionary<string, int> _nodeCounts = new(StringComparer.Ordinal);

    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not DiagramNodeAdded added) { continue; }
            var count = _nodeCounts.GetValueOrDefault(added.CanvasId) + 1;
            _nodeCounts[added.CanvasId] = count;
            yield return new DiagramCanvasRendered(added.CanvasId, count);
        }

        await Task.CompletedTask;
    }
}
