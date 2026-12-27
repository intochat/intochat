using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Knowledge.Internal;

internal sealed class KnowledgeSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: KnowledgeSoftware.PackageId,
        SectionTitle: "Knowledge Graph & DecisionGate",
        Icon: "brain",
        Fields:
        [
            new SettingField("AutoRecompileThreshold", "Auto-Recompile Threshold", "number", "Minimum delta entries before recompiling Graph B."),
            new SettingField("MaxVennIntervalWidth", "Max Venn-Abers Interval Width", "number", "Calibration uncertainty ceiling for DecisionGate."),
        ],
        Section: SettingsSectionId.Ai);
}
