using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Memory.Internal;

internal sealed class MemorySettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: MemorySoftware.PackageId,
        SectionTitle: "Brain Memory & Grounding",
        Icon: "brain",
        Fields:
        [
            new SettingField("RequireVerbatimGrounding", "Require Verbatim Grounding", "boolean", "Reject ungrounded Decision memories lacking a StorageRef or verbatim quote."),
        ],
        Section: SettingsSectionId.Ai);
}
