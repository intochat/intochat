using Salesforce.Software.Crm.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace Salesforce.Software.Crm.Internal;

[GenerateSerializer]
internal sealed class SalesforceState
{
    [Id(0)] public Dictionary<string, string> OpportunityStages { get; set; } = new(StringComparer.Ordinal);
}

[GrainType(ISalesforceCrm.TypeName)]
internal sealed class SalesforceCrm(
    [PersistentState("salesforce-crm", "brain-state")] IPersistentState<SalesforceState> state,
    SalesforceApiClient api)
    : Neuron<SalesforceState>(state), ISalesforceCrm
{
    public Task<SalesforceQueryResult> QuerySoqlReadOnlyAsync(string soql, CancellationToken ct = default)
    {
        SoqlReadOnlyGuard.EnsureReadOnly(soql);
        return api.QueryAsync(soql, ct);
    }

    public async Task RecordOpportunityStageAsync(string opportunityId, string newStage, CancellationToken ct = default)
    {
        var oldStage = State.OpportunityStages.TryGetValue(opportunityId, out var prev) ? prev : string.Empty;
        State.OpportunityStages[opportunityId] = newStage;
        await Store(State);

        if (!string.Equals(oldStage, newStage, StringComparison.Ordinal))
        {
            var signal = new CrmOpportunityStageChanged(opportunityId, oldStage, newStage);
            await Emit(signal, ct);
            if (Services.GetService<IGrainSignalSink>() is { } sink)
            {
                await sink.PublishAsync(Id, signal, ephemeral: false, ct);
            }
        }
    }
}
