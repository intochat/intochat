using Orleans.Concurrency;

namespace Linear.Software.Linear.Contracts;

public sealed class LinearOptions
{
    public string GraphQlEndpoint { get; set; } = "https://api.linear.app/graphql";
}

[GenerateSerializer, Immutable, Alias("linear.issue.dto")]
public sealed record LinearIssueDto(
    [property: Id(0)] string Identifier,
    [property: Id(1)] string Title,
    [property: Id(2)] string StateName);

[Signal("linear.issue.updated")]
[GenerateSerializer, Immutable, Alias("linear.signal.issue-updated")]
public sealed record LinearIssueUpdated(
    [property: Id(0)] string TeamKey,
    [property: Id(1)] string Identifier,
    [property: Id(2)] string Title,
    [property: Id(3)] string StateName) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ILinearTeam : INeuron
{
    const string TypeName = "linear.team";

    Task<int> SyncIssuesAsync(CancellationToken ct = default);

    [ReadOnly]
    Task<LinearIssueDto[]> ListIssuesAsync(CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ILinearIssue : INeuron
{
    const string TypeName = "linear.issue";

    Task<LinearIssueDto> TransitionStateAsync(string stateName, CancellationToken ct = default);
}
