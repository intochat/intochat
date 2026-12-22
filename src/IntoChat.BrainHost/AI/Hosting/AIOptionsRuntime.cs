using IntoChat.Host.ServiceDefaults;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Options;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.AI;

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
