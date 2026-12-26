using Linear.Software.Linear.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace Linear.Software.Linear.Internal;

[GenerateSerializer]
internal sealed class LinearTeamState
{
    [Id(0)] public Dictionary<string, LinearIssueDto> Issues { get; set; } = new(StringComparer.Ordinal);
}

[GenerateSerializer]
internal sealed class LinearIssueState
{
    [Id(0)] public string CurrentState { get; set; } = "Backlog";
}

[GrainType(ILinearTeam.TypeName)]
internal sealed class LinearTeam(
    [PersistentState("linear-team", "brain-state")] IPersistentState<LinearTeamState> state,
    LinearGraphQlClient api)
    : Neuron<LinearTeamState>(state), ILinearTeam
{
    public async Task<int> SyncIssuesAsync(CancellationToken ct = default)
    {
        var issues = await api.ListTeamIssuesAsync(Id.Key, ct);
        var updated = 0;
        foreach (var issue in issues)
        {
            if (!State.Issues.TryGetValue(issue.Identifier, out var existing) || existing != issue)
            {
                State.Issues[issue.Identifier] = issue;
                var signal = new LinearIssueUpdated(Id.Key, issue.Identifier, issue.Title, issue.StateName);
                await Emit(signal, ct);
                if (Services.GetService<IGrainSignalSink>() is { } sink)
                {
                    await sink.PublishAsync(Id, signal, ephemeral: false, ct);
                }

                updated++;
            }
        }

        await Store(State);
        return updated;
    }

    public Task<LinearIssueDto[]> ListIssuesAsync(CancellationToken ct = default)
        => Task.FromResult(State.Issues.Values.ToArray());
}

[GrainType(ILinearIssue.TypeName)]
internal sealed class LinearIssue(
    [PersistentState("linear-issue", "brain-state")] IPersistentState<LinearIssueState> state,
    LinearGraphQlClient api)
    : Neuron<LinearIssueState>(state), ILinearIssue
{
    public async Task<LinearIssueDto> TransitionStateAsync(string stateName, CancellationToken ct = default)
    {
        var updated = await api.TransitionIssueAsync(Id.Key, stateName, ct);
        State.CurrentState = stateName;
        await Store(State);
        return updated;
    }
}
