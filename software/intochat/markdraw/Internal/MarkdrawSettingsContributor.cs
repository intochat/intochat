using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Markdraw.Internal;

internal sealed class MarkdrawSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: MarkdrawSoftware.PackageId,
        SectionTitle: "Markdraw Canvas",
        Icon: "pen-tool",
        Fields:
        [
            new SettingField("MaxNodesPerBoard", "Max Nodes Per Board", "number", "Upper bound on diagram nodes per Markdraw board."),
        ],
        Section: SettingsSectionId.Apps);
}
