using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Settings;

public enum SettingsSectionId
{
    General = 0,
    Appearance = 1,
    Desktop = 2,
    Ai = 3,
    Vault = 4,
    Apps = 5,
    Connections = 6,
    ArtCraft = 7,
    Files = 8,
    Voice = 9,
    People = 10,
    Notifications = 11,
    Keyboard = 12,
    Danger = 13,
}

public sealed record SecretSlotRequest(
    string SecretName,
    string DisplayLabel,
    string Description,
    string? ProviderHint = null,
    bool Required = true);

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
    IReadOnlyList<SettingField> Fields,
    SettingsSectionId Section = SettingsSectionId.Apps,
    IReadOnlyList<SecretSlotRequest>? SecretSlots = null);

public interface ISettingsContributor
{
    SettingsSchema DescribeSettings();
}
