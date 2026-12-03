using System.Reflection;
using DigitalBrain.Runtime.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.Modules;

/// <summary>
/// Typed, AOT-safe contract for an OS module that participates in host composition.
/// Modules implementing this interface avoid reflection-based metadata and service-registration probing.
/// </summary>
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
