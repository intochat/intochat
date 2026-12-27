using System.Text.Json;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;

namespace GitHub.Software.GitHub.Internal;

internal sealed class GitHubConnectorDescriptor : IConnectorDescriptor
{
    public ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new ConnectorDescriptor(
            Id: "github",
            DisplayName: "GitHub",
            BrandAsset: "assets/icons/brands/github.png",
            Category: "Developer",
            Summary: "Repositories, Pull Requests, Reviews, and Issues over PIN-Vault token.",
            IsConfigured: false,
            DocsUrl: "https://docs.github.com/rest"));
}

internal sealed class GitHubSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: GitHubSoftware.PackageId,
        SectionTitle: "GitHub",
        Icon: "plug",
        Fields:
        [
            new SettingField("connector.github.token", "GitHub Personal Access / OAuth Token", "string", "Stored in Ring-0 PIN-Vault and injected via SecretHeaderBinding.", Secret: true),
        ],
        Section: SettingsSectionId.Connections);
}

internal sealed class GitHubToolContributor : ISoftwareToolContributor
{
    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor("github_list_prs", "List open pull requests for a GitHub repository.", RequiresApproval: false),
    ];

    public Task<string> InvokeAsync(BrainId brain, string toolName, JsonElement arguments, CancellationToken ct = default)
        => Task.FromResult("{\"connector\":\"github\",\"status\":\"ready\"}");
}
