using IntoChat.Modules;
using IntoChat.Modules.Options;

namespace IntoChat.Aspire.Hosting;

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
