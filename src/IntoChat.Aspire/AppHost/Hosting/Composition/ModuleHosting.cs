using IntoChat.Modules.Options;
using IntoChat.Software;

namespace IntoChat.Aspire.Hosting;

public abstract class ModuleHosting<TSoftware> : IIntoChatOSModuleHosting where TSoftware : ISoftware
{
    public virtual ModuleId Module { get; } = TSoftware.Descriptor.RuntimeId;

    public virtual void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ProjectSecrets(brain);
    }

    protected virtual void ProjectSecrets(IntoChatOSBuilder brain) => ModuleSecretProjection.Project(brain, TSoftware.Descriptor);
}
