using IntoChat.Modules.Configuration;

namespace IntoChat.Aspire.Hosting;

public static class HostingModuleOptions
{
    static HostingModuleOptions() => ModuleConfigurationOptions.Current = new() { Root = "IntoChatOS" };

    internal static Dictionary<string, string?> Flatten<T>(T options, string id) where T : notnull, new()
        => ModuleConfiguration.Flatten(options, ModuleConfiguration.ModuleOptionsSection(id), omitDefaults: true);
}
