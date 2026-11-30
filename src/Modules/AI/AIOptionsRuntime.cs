using DigitalBrain.Modules.Options;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI;

// IOptions<AIOptions> is bound from the module manifest settings; this is the one direct read for
// construction-time consumers. Legacy AI:Default:* keys are mapped onto AI:Roles here as well as via DI.
internal static class AIOptionsRuntime
{
#pragma warning disable CA2255
    [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
    internal static void InitializeConfigurationRoot() => DigitalBrain.Modules.Configuration.ModuleConfigurationOptions.Current = new() { Root = "IntoChatOS" };

    internal static AIOptions Read(IConfiguration configuration)
    {
        var options = configuration.GetModuleOptions<AIOptions>("ai");
        LegacyDefaultsAlias.Apply(options, configuration);
        // The same rule the options' post-configure applies: from the topology, never from settings.
        options.LoopbackReachable = IntoChat.OS.Host.ServiceDefaults.BindPolicy.IsLocal(configuration);
        return options;
    }
}
