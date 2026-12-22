using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.Artcraft.Gridcraft;

public sealed record WorkbookOpenRequested(string FilePath, string? SheetName) : Signal;

public sealed record WorkbookReady(string FilePath, string SheetName) : Signal;

public sealed class GridCraftNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not WorkbookOpenRequested req) { continue; }
            yield return new WorkbookReady(req.FilePath, req.SheetName ?? "Sheet1");
        }

        await Task.CompletedTask;
    }
}
