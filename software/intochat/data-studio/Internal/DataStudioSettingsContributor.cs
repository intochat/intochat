using IntoChat.Sdk.Settings;

namespace IntoChat.Software.DataStudio.Internal;

internal sealed class DataStudioSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: DataStudioSoftware.PackageId,
        SectionTitle: "Data Studio",
        Icon: "database",
        Fields:
        [
            new SettingField("DefaultMaxRows", "Default Max Rows", "number", "Row limit applied to read-only SQL and Cypher queries."),
        ],
        Section: SettingsSectionId.Apps);
}
