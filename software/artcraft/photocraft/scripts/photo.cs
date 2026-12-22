using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.Artcraft.Photocraft;

public sealed record ImageEditRequested(string ImagePath, string Operation) : Signal;

public sealed record ImageEditCompleted(string ImagePath, string LayerName) : Signal;

public sealed class PhotoCraftNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not ImageEditRequested req) { continue; }
            yield return new ImageEditCompleted(req.ImagePath, $"adjustment:{req.Operation}");
        }

        await Task.CompletedTask;
    }
}
