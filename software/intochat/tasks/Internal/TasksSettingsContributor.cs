using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Tasks.Internal;

internal sealed class TasksSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: TasksSoftware.PackageId,
        SectionTitle: "Tasks & Kanban",
        Icon: "check-square",
        Fields:
        [
            new SettingField("MaxTasksPerBoard", "Max Tasks Per Board", "number", "Upper bound on persisted tasks per workspace board."),
        ],
        Section: SettingsSectionId.Apps);
}
