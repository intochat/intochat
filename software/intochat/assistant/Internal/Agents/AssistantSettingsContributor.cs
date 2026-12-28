using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Assistant.Internal.Agents;

internal sealed class AssistantSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: AssistantSoftware.PackageId,
        SectionTitle: "AI Assistant Identity & Persona",
        Icon: "sparkles",
        Fields:
        [
            new SettingField("AssistantName", "Assistant Name", "string", "Display name for your primary IntoChat assistant (default: Ino)."),
            new SettingField("AssistantTone", "Assistant Tone", "string", "Communication style used by your assistant."),
            new SettingField("AssistantInstructions", "Custom Instructions", "string", "Optional standing instructions for your assistant."),
        ],
        Section: SettingsSectionId.Ai);
}
