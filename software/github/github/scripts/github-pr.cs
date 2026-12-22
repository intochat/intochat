using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.Github.Github;

public sealed record PullRequestReviewRequested(string Repository, int PullRequestNumber) : Signal;

public sealed record PullRequestSummaryReady(string Repository, int PullRequestNumber, string Status) : Signal;

public sealed class GitHubPullRequestNeuron(NeuronId id) : INeuron
{
    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is not PullRequestReviewRequested req) { continue; }
            yield return new PullRequestSummaryReady(req.Repository, req.PullRequestNumber, "queued");
        }

        await Task.CompletedTask;
    }
}
