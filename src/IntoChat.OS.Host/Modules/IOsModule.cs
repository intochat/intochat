using System.Reflection;
using DigitalBrain.Runtime.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.Modules;

public interface IOsModule
{
    int Order => 0;
    bool RequiresContainer => false;
    string? LicenseProduct => null;
    Assembly? Contracts => null;
    Type? Neurons => null;
    IReadOnlyList<ITopologyProfile> TopologyProfiles => [];
    bool LoadsUnder(string? topology) => true;
    void ConfigureServices(IServiceCollection services, IConfiguration configuration) { }
}
