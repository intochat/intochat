using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.Artcraft.Figcraft;

public sealed record DesignFrameRequested(string DocumentPath, string FrameName) : Signal;

public sealed record DesignFrameReady(string DocumentPath, string FrameName) : Signal;

public sealed class FigCraftNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not DesignFrameRequested req) { continue; }
            yield return new DesignFrameReady(req.DocumentPath, req.FrameName);
        }

        await Task.CompletedTask;
    }
}
