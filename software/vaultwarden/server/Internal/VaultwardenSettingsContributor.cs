using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;

namespace Vaultwarden.Software.Server.Internal;

internal sealed class VaultwardenSettingsContributor(ISecretStatus? secretStatus = null)
    : ISettingsContributor, IConnectorDescriptor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: VaultwardenSoftware.PackageId,
        SectionTitle: "Vaultwarden",
        Icon: "shield-check",
        Fields:
        [
            new SettingField(
                "vaultwarden.endpoint",
                "Vaultwarden Server URL",
                "text",
                "Self-hosted Bitwarden-compatible vault endpoint (http://localhost:8081)."),
            new SettingField(
                "vaultwarden.zero_plaintext",
                "Zero-Plaintext SecretRef Mode",
                "toggle",
                "Never expose decrypted cipher bodies to prompts or logs."),
        ],
        Section: SettingsSectionId.Vault,
        SecretSlots:
        [
            new SecretSlotRequest(
                SecretName: "connector.vaultwarden.access_token",
                DisplayLabel: "Vaultwarden Access Token",
                Description: "Access token for self-hosted Vaultwarden API.",
                ProviderHint: "vaultwarden",
                Required: true),
        ]);

    public async ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default)
    {
        var configured = false;
        if (secretStatus is not null)
        {
            try
            {
                configured = await secretStatus.IsConfiguredAsync(new BrainId("local"), "connector.vaultwarden.access_token", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        return new ConnectorDescriptor(
            Id: "vaultwarden",
            DisplayName: "Vaultwarden",
            BrandAsset: "assets/icons/brands/vaultwarden.png",
            Category: "Vault & Secrets",
            Summary: "Self-hosted Bitwarden-compatible zero-plaintext external secret source.",
            IsConfigured: configured,
            DocsUrl: "https://github.com/dani-garcia/vaultwarden");
    }
}
