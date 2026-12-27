using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Spaces.Internal;

internal sealed class SpacesSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: SpacesSoftware.PackageId,
        SectionTitle: "Spaces & Collaborators",
        Icon: "users",
        Fields:
        [
            new SettingField("MaxChannelsPerSpace", "Max Channels Per Space", "number", "Maximum channels allowed per collaborative Space."),
            new SettingField("MaxMembersPerSpace", "Max Members Per Space", "number", "Maximum E2EE members allowed per Space."),
        ],
        Section: SettingsSectionId.People);
}
