using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.Linear.Linear;

public sealed record LinearIssueSyncRequested(string TeamKey, string IssueId) : Signal;

public sealed record LinearBoardUpdated(string TeamKey, string IssueId) : Signal;

public sealed class LinearBoardNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not LinearIssueSyncRequested req) { continue; }
            yield return new LinearBoardUpdated(req.TeamKey, req.IssueId);
        }

        await Task.CompletedTask;
    }
}
