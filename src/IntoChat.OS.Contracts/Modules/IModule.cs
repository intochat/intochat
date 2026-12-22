using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules;

public interface IModule
{
    static abstract ModuleDescriptor Descriptor { get; }

    static virtual void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
    }
}

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class IntoChatModuleAttribute(Type moduleType) : Attribute
{
    public Type ModuleType { get; } = moduleType ?? throw new ArgumentNullException(nameof(moduleType));
}
