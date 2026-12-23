using IntoChat.Modules.Configuration;
using IntoChat.Modules.Options;
using IntoChat.Aspire.Hosting;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Modules.AI.Aspire.Hosting;

public sealed class AIModuleHosting : ModuleHosting<IntoChat.BrainHost.BrainHostModule>
{
    public override ModuleId Module { get; } = new("ai");
    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var options = new AiRuntimeOptions();
        brain.GetModuleConfiguration("ai").GetSection(ModuleConfiguration.ModuleOptionsSection("ai")).Bind(options);
        AIHostingExtensions.ConfigureDeclaration(brain, options);
    }
}
