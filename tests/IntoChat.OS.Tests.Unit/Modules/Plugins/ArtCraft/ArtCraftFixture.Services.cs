using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.ArtCraft.Tests;

public sealed partial class ArtCraftFixture
{
    // A deployment with no ArtCraft MCP suite endpoint configured.
    private static void ConfigureBoth(IServiceCollection services)
        => services.AddOptions<ArtCraftModuleOptions>();
}
