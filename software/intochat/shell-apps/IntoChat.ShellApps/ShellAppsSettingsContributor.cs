using IntoChat.Settings;

namespace IntoChat.ShellApps;

public sealed class ShellAppsSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: ShellAppsSoftware.PackageId,
        SectionTitle: "Shell Apps",
        Icon: "layout-grid",
        Fields:
        [
            new SettingField("maxMountedBehaviors", "Max Mounted Behaviors", "number", "Maximum number of mounted reactive behavior scripts per brain."),
            new SettingField("defaultGalleryPageSize", "Media Gallery Page Size", "number", "Default number of items per media gallery page."),
            new SettingField("enableBrowser", "Enable Browser App", "boolean", "Enable the built-in shell browser app."),
            new SettingField("enableCalls", "Enable Calls App", "boolean", "Enable voice and video calls in the shell."),
        ]);
}
