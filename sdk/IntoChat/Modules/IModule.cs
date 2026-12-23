using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules;

public interface IModule
{
    static abstract ModuleDescriptor Descriptor { get; }

    static virtual void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
    }
}
