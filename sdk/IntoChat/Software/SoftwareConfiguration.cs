using Microsoft.Extensions.Configuration;

namespace IntoChat.Software;

public static class SoftwareConfiguration
{
    public const string Root = "IntoChatOS";
    public const string SoftwareSectionName = "IntoChatOS:Software";

    public static string Section(SoftwareId id) => $"{SoftwareSectionName}:{id.Owner}:{id.Name}";

    public static string Section(string owner, string name) => $"{SoftwareSectionName}:{owner}:{name}";

    public static string EnabledKey(SoftwareId id) => $"{Section(id)}:Enabled";

    public static string EnabledKey(string owner, string name) => $"{Section(owner, name)}:Enabled";

    public static bool IsEnabled(IConfiguration configuration, SoftwareId id)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetValue<bool?>(EnabledKey(id)) ?? true;
    }

    public static bool IsEnabled(IConfiguration configuration, string owner, string name)
        => IsEnabled(configuration, new SoftwareId(owner, name));

    public static string EnvironmentName(string configurationKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationKey);
        return configurationKey.Replace(":", "__", StringComparison.Ordinal);
    }

    public static string EnvironmentName(string configurationRoot, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return EnvironmentName($"{configurationRoot}:{name}");
    }
}
