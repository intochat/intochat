using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;

namespace OnePassword.Software.Connect.Internal;

internal sealed class OnePasswordSettingsContributor(ISecretStatus? secretStatus = null)
    : ISettingsContributor, IConnectorDescriptor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: OnePasswordSoftware.PackageId,
        SectionTitle: "1Password Connect",
        Icon: "key-round",
        Fields:
        [
            new SettingField(
                "1password.endpoint",
                "Connect Server URL",
                "text",
                "Local 1Password Connect endpoint (http://localhost:8080)."),
            new SettingField(
                "1password.zero_plaintext",
                "Zero-Plaintext SecretRef Mode",
                "toggle",
                "Expose only opaque SecretRef handles to apps and connectors."),
        ],
        Section: SettingsSectionId.Vault,
        SecretSlots:
        [
            new SecretSlotRequest(
                SecretName: "connector.1password.connect_token",
                DisplayLabel: "1Password Connect Token",
                Description: "Bearer token for local 1Password Connect server.",
                ProviderHint: "1password",
                Required: true),
        ]);

    public async ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default)
    {
        var configured = false;
        if (secretStatus is not null)
        {
            try
            {
                configured = await secretStatus.IsConfiguredAsync(new BrainId("local"), "connector.1password.connect_token", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        return new ConnectorDescriptor(
            Id: "1password-connect",
            DisplayName: "1Password Connect",
            BrandAsset: "assets/icons/brands/1password.png",
            Category: "Vault & Secrets",
            Summary: "Zero-plaintext external secret source via 1Password Connect.",
            IsConfigured: configured,
            DocsUrl: "https://developer.1password.com/docs/connect/");
    }
}
