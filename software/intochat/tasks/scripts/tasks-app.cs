using System.Runtime.CompilerServices;
using System.Text;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Tasks;

public sealed record TaskMoved(string TaskId, string TargetColumn) : Signal;

public sealed record TaskBoardUpdated(string TaskId, string Column) : Signal;

public sealed class TasksBoardNeuron(NeuronId id, ISoftwareStateProvider? store = null) : INeuron
{
    private static readonly SoftwareId OwnerId = new("intochat", "tasks");

    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not TaskMoved moved) { continue; }
            if (store is not null)
            {
                await store.WriteAsync(OwnerId, $"tasks/{moved.TaskId}/column", Encoding.UTF8.GetBytes(moved.TargetColumn), ct);
            }

            yield return new TaskBoardUpdated(moved.TaskId, moved.TargetColumn);
        }
    }
}
