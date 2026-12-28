using IntoChat.Access;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;

namespace Google.Software.Drive.Internal;

internal sealed class GoogleDriveSettingsContributor(
    ISecretStatus? secretStatus = null,
    ICallerAmbient? callerAmbient = null)
    : ISettingsContributor, IConnectorDescriptor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: GoogleDriveSoftware.PackageId,
        SectionTitle: "Google Drive Mount",
        Icon: "hard-drive",
        Fields:
        [
            new SettingField(
                "gdrive.root_folder",
                "Mounted Drive Folder",
                "text",
                "Drive root folder ID ('root' for My Drive)."),
            new SettingField(
                "gdrive.read_only",
                "Read-Only Mount",
                "toggle",
                "Block write operations from apps and Assistant."),
        ],
        Section: SettingsSectionId.Files,
        SecretSlots:
        [
            new SecretSlotRequest(
                SecretName: "oauth_token",
                DisplayLabel: "Google Drive OAuth Token",
                Description: "OAuth 2.0 token stored exclusively in PIN-Vault.",
                ProviderHint: "google-drive",
                Required: true),
        ]);

    public async ValueTask<ConnectorDescriptor> DescribeConnectorAsync(CancellationToken ct = default)
    {
        var configured = false;
        if (secretStatus is not null)
        {
            try
            {
                var brainId = callerAmbient?.Current?.Brain ?? new BrainId("owner");
                configured = await secretStatus.IsConfiguredAsync(brainId, "oauth_token", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        return new ConnectorDescriptor(
            Id: "google-drive",
            DisplayName: "Google Drive",
            BrandAsset: "assets/icons/brands/gdrive.png",
            Category: "Files & Cloud Storage",
            Summary: "Mount Google Drive v3 folders natively as storage://gdrive/.",
            IsConfigured: configured,
            DocsUrl: "https://developers.google.com/drive/api/v3/about-sdk");
    }
}
