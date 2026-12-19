using System.Reflection;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Options;

namespace IntoChat.OS.Aspire.Hosting;

public abstract class ModuleHosting<TModule> : IIntoChatOSModuleHosting where TModule : class, new()
{
    public ModuleId Module { get; } = HostedModuleId.Of(typeof(TModule));

    public virtual void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ProjectSecrets(brain);
    }

    protected virtual void ProjectSecrets(IntoChatOSBuilder brain) => ModuleSecretProjection.Project(brain, typeof(TModule));
}

internal static class HostedModuleId
{
    public static ModuleId Of(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var id = type.GetCustomAttribute<ModuleAttribute>()?.Id
            ?? throw new InvalidOperationException($"{type.FullName} has no [Module(id)].");
        return new ModuleId(id);
    }
}
