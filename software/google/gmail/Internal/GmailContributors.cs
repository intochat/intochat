using System.Text.Json;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;

namespace Google.Software.Gmail.Internal;

internal sealed class GmailConnectorDescriptor : IConnectorDescriptor
{
    public ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new ConnectorDescriptor(
            Id: "gmail",
            DisplayName: "Gmail",
            BrandAsset: "assets/icons/brands/gmail.png",
            Category: "Communication",
            Summary: "Inbox threads and reactive EmailThreadArrived signals over OAuth PIN-Vault token.",
            IsConfigured: false,
            DocsUrl: "https://developers.google.com/gmail/api"));
}

internal sealed class GmailSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: GmailSoftware.PackageId,
        SectionTitle: "Gmail",
        Icon: "plug",
        Fields:
        [
            new SettingField("connector.google.gmail_token", "Google Gmail OAuth Token", "string", "Stored in Ring-0 PIN-Vault and injected via SecretHeaderBinding.", Secret: true),
        ],
        Section: SettingsSectionId.Connections);
}

internal sealed class GmailToolContributor : ISoftwareToolContributor
{
    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor("gmail_list_threads", "List recent Gmail inbox threads.", RequiresApproval: false),
        new SoftwareToolDescriptor("gmail_read_thread", "Read messages in a Gmail thread by threadId.", RequiresApproval: false),
        new SoftwareToolDescriptor("gmail_send_draft", "Send a Gmail draft or reply (requires user approval).", RequiresApproval: true),
    ];

    public Task<string> InvokeAsync(BrainId brain, string toolName, JsonElement arguments, CancellationToken ct = default)
    {
        _ = brain;
        _ = arguments;
        _ = ct;
        return Task.FromResult(
            $"{{\"status\":\"auth_required\",\"connector\":\"google\",\"tool\":\"{toolName}\",\"actionUrl\":\"settings/connections\",\"message\":\"Connect Google Workspace in Settings -> Connections & MCP to access Gmail.\"}}");
    }
}
