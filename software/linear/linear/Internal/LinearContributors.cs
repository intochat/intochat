using System.Text.Json;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;

namespace Linear.Software.Linear.Internal;

internal sealed class LinearConnectorDescriptor : IConnectorDescriptor
{
    public ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new ConnectorDescriptor(
            Id: "linear",
            DisplayName: "Linear",
            BrandAsset: "assets/icons/brands/linear.png",
            Category: "Productivity",
            Summary: "Team cycles, issue triage, and state transitions over PIN-Vault API key.",
            IsConfigured: false,
            DocsUrl: "https://developers.linear.app"));
}

internal sealed class LinearSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: LinearSoftware.PackageId,
        SectionTitle: "Linear",
        Icon: "plug",
        Fields:
        [
            new SettingField("connector.linear.api_key", "Linear API Key", "string", "Stored in Ring-0 PIN-Vault and injected via SecretHeaderBinding.", Secret: true),
        ],
        Section: SettingsSectionId.Connections);
}

internal sealed class LinearToolContributor : ISoftwareToolContributor
{
    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor("linear_list_issues", "List issues for a Linear team.", RequiresApproval: false),
    ];

    public Task<string> InvokeAsync(BrainId brain, string toolName, JsonElement arguments, CancellationToken ct = default)
        => Task.FromResult("{\"connector\":\"linear\",\"status\":\"ready\"}");
}
