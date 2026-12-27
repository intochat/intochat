using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Files.Internal;

internal sealed class FilesSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: FilesSoftware.PackageId,
        SectionTitle: "Local Folder Custody & Leases",
        Icon: "shield-check",
        Fields:
        [
            new SettingField(
                "files.direct_save_lease",
                "Direct Ctrl+S Custody Leases",
                "toggle",
                "Allow consented local folders to receive atomic ArtCraft Ctrl+S saves with FastCDC rollback."),
            new SettingField(
                "files.hard_deny_enforced",
                "HardDenyList Protection (.ssh, .intochat)",
                "toggle",
                "Always block sensitive host directories from local disk storage mounts."),
        ],
        Section: SettingsSectionId.Files);
}
