using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.Artcraft.Filmcraft;

public sealed record SequenceRenderRequested(string ProjectPath, string SequenceId) : Signal;

public sealed record SequencePreviewReady(string ProjectPath, string SequenceId) : Signal;

public sealed class FilmCraftNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not SequenceRenderRequested req) { continue; }
            yield return new SequencePreviewReady(req.ProjectPath, req.SequenceId);
        }

        await Task.CompletedTask;
    }
}
