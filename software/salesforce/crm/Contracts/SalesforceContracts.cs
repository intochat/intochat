using Orleans.Concurrency;

namespace Salesforce.Software.Crm.Contracts;

public sealed class SalesforceOptions
{
    public string InstanceUrl { get; set; } = "https://login.salesforce.com/";
}

[GenerateSerializer, Immutable, Alias("salesforce.query.result")]
public sealed record SalesforceQueryResult(
    [property: Id(0)] int TotalSize,
    [property: Id(1)] string[] RecordIds);

[Signal("salesforce.opportunity.stage-changed")]
[GenerateSerializer, Immutable, Alias("salesforce.signal.opp-stage-changed")]
public sealed record CrmOpportunityStageChanged(
    [property: Id(0)] string OpportunityId,
    [property: Id(1)] string OldStage,
    [property: Id(2)] string NewStage) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface ISalesforceCrm : INeuron
{
    const string TypeName = "salesforce.crm";

    [ReadOnly]
    Task<SalesforceQueryResult> QuerySoqlReadOnlyAsync(string soql, CancellationToken ct = default);

    Task RecordOpportunityStageAsync(string opportunityId, string newStage, CancellationToken ct = default);
}
