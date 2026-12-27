using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Cloud.Internal;

internal sealed class CloudDriveSettingsContributor(ISecretStatus? secretStatus = null)
    : ISettingsContributor, IConnectorDescriptor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: CloudSoftware.PackageId,
        SectionTitle: "IntoChat Cloud Drive",
        Icon: "cloud",
        Fields:
        [
            new SettingField(
                "cloud.endpoint",
                "Cloud Endpoint",
                "text",
                "Sovereign IntoChat Cloud endpoint (https://cloud.intochat.ai/)."),
            new SettingField(
                "cloud.cas_replication",
                "Encrypted ShardCid Sync",
                "toggle",
                "Replicate encrypted FastCDC shards to storage://cloud/."),
        ],
        Section: SettingsSectionId.Files,
        SecretSlots:
        [
            new SecretSlotRequest(
                SecretName: "cloud.device_token",
                DisplayLabel: "IntoChat Cloud Device Link Token",
                Description: "Device link credential stored in PIN-Vault.",
                ProviderHint: "intochat-cloud",
                Required: true),
        ]);

    public async ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default)
    {
        var configured = false;
        if (secretStatus is not null)
        {
            try
            {
                configured = await secretStatus.IsConfiguredAsync(new BrainId("local"), "cloud.device_token", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        return new ConnectorDescriptor(
            Id: "intochat-cloud",
            DisplayName: "IntoChat Cloud Drive",
            BrandAsset: "assets/icons/apps/files.png",
            Category: "Files & Cloud Storage",
            Summary: "Encrypted FastCDC cloud drive (storage://cloud/) and OAuth integration broker.",
            IsConfigured: configured,
            DocsUrl: "https://intochat.ai/docs/cloud");
    }
}
