using DigitalBrain.Modules;
using DigitalBrain.Capabilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;

namespace DigitalBrain.Runtime.Orleans;

public sealed class LocalCloudProfile : ITopologyProfile, IRuntimeOptionsHolder
{
    public static CapabilityId Circle { get; } = new("circle", 1);

    private readonly RuntimeOptions _options;
    private readonly LocalProfile _local;

    public LocalCloudProfile(RuntimeOptions? options = null)
    {
        _options = options ?? RuntimeOptions.Default;
        _local = new LocalProfile(_options);
    }

    public RuntimeOptions Options => _options;

    public Topology Topology => Topology.LocalCloud;

    public Bindings Bindings => _local.Bindings;

    public Services Services => _local.Services;

    public IReadOnlyDictionary<string, string?> Defaults => _local.Defaults;

    public IEnumerable<TopologyIssue> Validate(IConfiguration configuration, IReadOnlyList<ModuleManifest> modules)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(modules);
        foreach (var issue in _local.Validate(configuration, modules)) { yield return issue; }

        var address = configuration[_options.CloudServerAddressKey];
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            yield return new TopologyIssue(_options.CloudServerAddressKey, "Topology=local+cloud requires an absolute https server address.");
        }
        if (!modules.Any(module => module.Provides.Contains(Circle)))
        {
            yield return new TopologyIssue("modules", $"Topology=local+cloud requires a loaded module that provides {Circle}.");
        }
    }

    public void ConfigureConfiguration(IConfigurationBuilder builder, TopologyContext context) => _local.ConfigureConfiguration(builder, context);

    public void ConfigureSilo(ISiloBuilder silo, TopologyContext context) => _local.ConfigureSilo(silo, context);

    public void ConfigureServices(IServiceCollection services, TopologyContext context) => _local.ConfigureServices(services, context);
}
