using System.Text.Json;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;

namespace Salesforce.Software.Crm.Internal;

internal sealed class SalesforceConnectorDescriptor : IConnectorDescriptor
{
    public ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new ConnectorDescriptor(
            Id: "salesforce",
            DisplayName: "Salesforce CRM",
            BrandAsset: "assets/icons/brands/salesforce.png",
            Category: "Enterprise CRM",
            Summary: "Read-only SOQL pipeline analytics and CrmOpportunityStageChanged signals.",
            IsConfigured: false,
            DocsUrl: "https://developer.salesforce.com"));
}

internal sealed class SalesforceSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: SalesforceSoftware.PackageId,
        SectionTitle: "Salesforce CRM",
        Icon: "plug",
        Fields:
        [
            new SettingField("connector.salesforce.access_token", "Salesforce OAuth Access Token", "string", "Stored in Ring-0 PIN-Vault and injected via SecretHeaderBinding.", Secret: true),
        ],
        Section: SettingsSectionId.Connections);
}

internal sealed class SalesforceToolContributor : ISoftwareToolContributor
{
    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor("salesforce_query_soql", "Execute a read-only SOQL query against Salesforce CRM.", RequiresApproval: false),
    ];

    public Task<string> InvokeAsync(BrainId brain, string toolName, JsonElement arguments, CancellationToken ct = default)
    {
        if (arguments.TryGetProperty("soql", out var soqlProp) && soqlProp.ValueKind == JsonValueKind.String)
        {
            SoqlReadOnlyGuard.EnsureReadOnly(soqlProp.GetString() ?? string.Empty);
        }

        return Task.FromResult("{\"connector\":\"salesforce\",\"status\":\"ready\"}");
    }
}
