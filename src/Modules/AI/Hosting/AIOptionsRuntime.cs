using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;
using IntoChat.OS.Host.ServiceDefaults;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI;

internal static class AIOptionsRuntime
{
    internal static AIOptions Read(IConfiguration configuration)
    {
        ModuleConfigurationOptions.Current = new() { Root = "IntoChatOS" };
        var options = configuration.GetModuleOptions<AIOptions>("ai");
        options.EgressHost = EgressHosting.HostOf(configuration);
        return options;
    }
}
