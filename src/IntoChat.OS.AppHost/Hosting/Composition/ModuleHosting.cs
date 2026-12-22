using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Options;

namespace IntoChat.OS.Aspire.Hosting;

public abstract class ModuleHosting<TModule> : IIntoChatOSModuleHosting where TModule : IModule
{
    public virtual ModuleId Module { get; } = TModule.Descriptor.Id;

    public virtual void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ProjectSecrets(brain);
    }

    protected virtual void ProjectSecrets(IntoChatOSBuilder brain) => ModuleSecretProjection.Project(brain, TModule.Descriptor);
}
