using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Engineering;

public sealed record WorkflowCommandInvoked(string Command, string Topic) : Signal;

public sealed record WorkflowStageActivated(string Command, string Stage, string Topic) : Signal;

public sealed class EngineeringWorkflowNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not WorkflowCommandInvoked cmd) { continue; }
            var stage = cmd.Command switch
            {
                "@brainstorm" => "explore-options",
                "@grill" => "stress-test-assumptions",
                "@plan" => "produce-execution-plan",
                _ => "codebase-review",
            };
            yield return new WorkflowStageActivated(cmd.Command, stage, cmd.Topic);
        }

        await Task.CompletedTask;
    }
}
