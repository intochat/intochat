using IntoChat.Modules.Options;
using IntoChat.Aspire.Hosting;

namespace IntoChat.Modules.AI.Aspire.Hosting;

public sealed class AIModuleHosting : ModuleHosting<IntoChat.BrainHost.BrainHostModule>
{
    public override ModuleId Module { get; } = new("ai");
    public override void Configure(IntoChatOSBuilder brain)
        => AIHostingExtensions.ConfigureDeclaration(brain,
            brain.GetModuleConfiguration("ai").GetModuleOptions<AiRuntimeOptions>("ai"));
}
