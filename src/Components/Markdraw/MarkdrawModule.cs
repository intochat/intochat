using DigitalBrain.Modules;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Markdraw;

/// <summary>Markdraw component module registering the Markdraw studio screen.</summary>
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

    public static System.Reflection.Assembly? Contracts => typeof(Contracts.IMarkdrawCanvasMount).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(new CompiledAppsRegistration(typeof(MarkdrawModule).Assembly));
    }
}
