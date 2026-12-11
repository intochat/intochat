using DigitalBrain.Modules.Options;
using IntoChat.OS.Aspire.Hosting;

namespace IntoChat.OS.Modules.AI.Aspire.Hosting;

public sealed class AIModuleHosting : ModuleHosting<AIModule>
{
    public override void Configure(IntoChatOSBuilder brain)
        => AIHostingExtensions.ConfigureDeclaration(brain,
            brain.GetModuleConfiguration("ai").GetModuleOptions<AIOptions>("ai"));
}
