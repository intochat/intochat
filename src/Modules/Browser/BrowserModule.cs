using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Modules.AI.Browser;
using IntoChat.OS.Modules.AI.Browser.Infrastructure;
using IntoChat.OS.Modules.AI.Browser.Presentation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Browser;

[IntoChat.OS.Modules.Module(ManifestName)]
public sealed partial class BrowserModule : IntoChat.OS.Modules.IModule
{
    public const string ManifestName = "browser";

    private static IntoChat.OS.Modules.ModuleDescriptor ConfigureDescriptor(IntoChat.OS.Modules.ModuleDescriptor descriptor)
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
