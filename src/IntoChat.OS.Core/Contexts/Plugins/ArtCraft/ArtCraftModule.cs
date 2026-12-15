using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
namespace IntoChat.OS.Modules.ArtCraft;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class ArtCraftModule : DigitalBrain.Modules.Module, IntoChat.OS.Host.Modules.IOsModule
{
    internal const string ManifestName = "artcraft";

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [DigitalBrain.Modules.Setting.Of<ArtCraftModuleOptions>(DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static bool RequiresContainer => true;
    bool IntoChat.OS.Host.Modules.IOsModule.RequiresContainer => RequiresContainer;

    public static System.Reflection.Assembly? Contracts => typeof(IArtCraftStudio).Assembly;
    System.Reflection.Assembly? IntoChat.OS.Host.Modules.IOsModule.Contracts => Contracts;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        // Studio MCP connections are established lazily on demand through ArtCraftStudioNeuron.Open / artcraft_activate_studio
        // rather than seeding 15 persistent IMcpToolConnection neurons (~880 tools) into every conversational turn.
    }
}
