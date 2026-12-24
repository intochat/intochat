using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Tasks;

public sealed record TaskMoved(string TaskId, string TargetColumn) : Signal;

public sealed record TaskBoardUpdated(string TaskId, string Column) : Signal;

public sealed class TasksBoardNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not TaskMoved moved) { continue; }
            yield return new TaskBoardUpdated(moved.TaskId, moved.TargetColumn);
        }

        await Task.CompletedTask;
    }
}
