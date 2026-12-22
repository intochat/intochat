using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.DataStudio;

public sealed record DataQueryRequested(string SourceKind, string QueryText) : Signal;

public sealed record DataQueryTableReady(string SourceKind, string QueryText, bool ReadOnly) : Signal;

public sealed class DataStudioNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not DataQueryRequested req) { continue; }
            var readOnly = string.Equals(req.SourceKind, "sqlite", StringComparison.OrdinalIgnoreCase);
            yield return new DataQueryTableReady(req.SourceKind, req.QueryText, readOnly);
        }

        await Task.CompletedTask;
    }
}
