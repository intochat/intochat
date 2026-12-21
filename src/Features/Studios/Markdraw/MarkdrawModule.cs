using DigitalBrain.Modules;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Markdraw;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class MarkdrawModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "markdraw";

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(MarkdrawModule).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (!services.Any(static d => d.ServiceType == typeof(CompiledAppsRegistration)
            && d.ImplementationInstance is CompiledAppsRegistration reg && reg.Assembly == typeof(MarkdrawModule).Assembly))
        {
            _ = services.AddSingleton(new CompiledAppsRegistration(typeof(MarkdrawModule).Assembly));
        }
    }
}
