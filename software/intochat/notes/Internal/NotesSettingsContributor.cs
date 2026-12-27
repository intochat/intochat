using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Notes.Internal;

internal sealed class NotesSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: NotesSoftware.PackageId,
        SectionTitle: "Notes & Voice Recorder",
        Icon: "file-text",
        Fields:
        [
            new SettingField("AutoMemoryThresholdSeconds", "Auto-Memory Threshold (seconds)", "number", "Voice notes at or above this duration are indexed to episodic Memory; shorter clips stay ephemeral dictation."),
        ],
        Section: SettingsSectionId.Apps);
}
