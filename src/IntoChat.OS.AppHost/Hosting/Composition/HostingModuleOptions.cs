using DigitalBrain.Modules.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public static class HostingModuleOptions
{
    static HostingModuleOptions() => ModuleConfigurationOptions.Current = new() { Root = "IntoChatOS" };

    internal static Dictionary<string, string?> Flatten<T>(T options, string id) where T : notnull, new()
        => ModuleConfiguration.Flatten(options, ModuleConfiguration.ModuleOptionsSection(id), omitDefaults: true);
}
