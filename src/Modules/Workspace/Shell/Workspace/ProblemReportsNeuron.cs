using DigitalBrain;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Flutter.Workspace;

[Neuron("ui.problem-reports", State = "problem-reports")]
internal sealed class ProblemReportsNeuron : Neuron<ProblemReportsState>, IProblemReports
{
    private const int MaxMessageLength = 4_000;

    public async Task<ProblemReport> Add(string workspaceId, string intentId, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(intentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (message.Length > MaxMessageLength)
        {
            throw new ArgumentException($"A problem report is limited to {MaxMessageLength} characters.", nameof(message));
        }

        var report = new ProblemReport(intentId, workspaceId, message, Context.Time.GetUtcNow());
        await Save(State with { Reports = [.. State.Reports, report] }, new ProblemReported(workspaceId, intentId));
        return report;
    }

    public Task<IReadOnlyList<ProblemReport>> Read() => Task.FromResult<IReadOnlyList<ProblemReport>>([.. State.Reports]);
}

[Signal("ui.problem-reported")]
internal sealed record ProblemReported(string WorkspaceId, string IntentId) : Signal;
