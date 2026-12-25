using IntoChat.Software;

namespace IntoChat.Settings;

public sealed record SettingField(
    string Key,
    string Label,
    string Kind,
    string? Description = null,
    bool Secret = false);

public sealed record SettingsSchema(
    SoftwareId Owner,
    string SectionTitle,
    string Icon,
    IReadOnlyList<SettingField> Fields);

public interface ISettingsContributor
{
    SettingsSchema DescribeSettings();
}
