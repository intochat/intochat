using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans;

public interface ITopologyProfile
{
    Topology Topology { get; }

    Bindings Bindings { get; }

    Services Services { get; }

    IReadOnlyDictionary<string, string?> Defaults { get; }

    IEnumerable<TopologyIssue> Validate(IConfiguration configuration, IReadOnlyList<ModuleManifest> modules);

    void ConfigureConfiguration(IConfigurationBuilder builder, TopologyContext context);

    void ConfigureSilo(ISiloBuilder silo, TopologyContext context);

    void ConfigureServices(IServiceCollection services, TopologyContext context);
}
