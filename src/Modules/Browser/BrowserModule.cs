using IntoChat.Host.Http.Surface;
using IntoChat.Modules.AI.Browser;
using IntoChat.Modules.AI.Browser.Infrastructure;
using IntoChat.Modules.AI.Browser.Presentation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Browser;

[IntoChat.Modules.Module(ManifestName)]
public sealed partial class BrowserModule : IntoChat.Modules.IModule
{
    public const string ManifestName = "browser";

    private static IntoChat.Modules.ModuleDescriptor ConfigureDescriptor(IntoChat.Modules.ModuleDescriptor descriptor)
        => descriptor with
        {
            ContractsAssembly = typeof(IBrowserSession).Assembly,
        };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = configuration;
        services.TryAddSingleton<BrowserSessionRegistry>();
        _ = services.AddModuleEndpoints(BrowserEndpoints.MapEndpoints);
    }
}
