using System.Collections.Concurrent;
using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans;

public sealed class BareMetalProfile : ITopologyProfile, IRuntimeOptionsHolder
{
    private static readonly ConcurrentDictionary<RuntimeOptions, Services> ServicesByOptions = new();
    private readonly RuntimeOptions _options;
    private readonly HashSet<string> _reserved;

    public BareMetalProfile(RuntimeOptions? options = null)
    {
        _options = options ?? RuntimeOptions.Default;
        _reserved = new(StringComparer.OrdinalIgnoreCase) { _options.PlatformGrainStorage };
        Services = ServicesFor(_options);
        Defaults = new Dictionary<string, string?> { [_options.AuthPostureKey] = "Open" };
    }

    public RuntimeOptions Options => _options;
    public Topology Topology => Topology.BareMetal;

    public static Bindings BareMetalBindings { get; } = new(
        ClusteringBinding.Localhost,
        GrainStoreBinding.File,
        RemindersBinding.File,
        SecretsBinding.HardwareCustody,
        HttpBinding.UnixSocket,
        SandboxBinding.ConfinedProcess,
        ModelBinding.LocalJail,
        UiBinding.NativeDrm)
    { ClusterStore = ClusterStoreBinding.HostBound };

    public Bindings Bindings => BareMetalBindings;

    public static Services ServicesFor(RuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ServicesByOptions.GetOrAdd(options, static o => new Services(
            [
                new ServiceProcess("os", o.OsImage, [TopologyContext.DefaultSiloPort], ["<Home>"],
                    [EnvironmentName(o.TopologyKey), EnvironmentName(o.HomeKey)]),
                new ServiceProcess("os-sandbox", o.SandboxImage, [], [], []),
            ],
            []));
    }

    public Services Services { get; }
    public IReadOnlyDictionary<string, string?> Defaults { get; }

    public IEnumerable<TopologyIssue> Validate(IConfiguration configuration, IReadOnlyList<ModuleManifest> modules)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(modules);
        if (configuration.GetValue(TopologyContext.GatewayPortKey, TopologyContext.NoGateway) != TopologyContext.NoGateway)
        {
            yield return new TopologyIssue(TopologyContext.GatewayPortKey,
                "must be 0 (NoGateway) on a bare-metal single-silo host; external cluster clients are forbidden.");
        }

        foreach (var module in modules)
        {
            foreach (var need in module.Needs.Where(n => n.Kind == NeedKind.State && n.Name is not null && _reserved.Contains(n.Name)))
            {
                yield return new TopologyIssue($"module {module.Id ?? "(unnamed)"}",
                    $"grain store {need.Name} is reserved by the runtime; choose another name.");
            }
        }
    }

    public void ConfigureConfiguration(IConfigurationBuilder builder, TopologyContext context)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(context);
        _ = builder.Add(new MachineKeyConfigurationSource(context.Home, context.Configuration, options: _options));
    }

    public void ConfigureSilo(ISiloBuilder silo, TopologyContext context)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(context);
        if (context.GatewayPort != TopologyContext.NoGateway)
        {
            throw new InvalidOperationException($"{TopologyContext.GatewayPortKey} must be {TopologyContext.NoGateway} on a bare-metal single-silo host.");
        }

        _ = silo.UseLocalhostClustering(context.SiloPort, TopologyContext.NoGateway);
        var diskBacked = !string.IsNullOrWhiteSpace(context.Home.State) && Path.IsPathFullyQualified(context.Home.State);
        ConfigureStores(silo, context, diskBacked);
        _ = silo.Services.AddKeyedSingleton<IGrainStorage>(_options.ClusterGrainStorage, new UnregisteredClusterStorage());

        if (diskBacked)
        {
            _ = silo.AddReminders();
            _ = silo.Services.AddSingleton<IReminderTable>(_ => new FileReminderTable(Path.Combine(context.Home.State, "reminders.json")));
        }
        else
        {
            _ = silo.UseInMemoryReminderService();
        }
    }

    public void ConfigureServices(IServiceCollection services, TopologyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Home.EnsureCreated();
    }

    private void ConfigureStores(ISiloBuilder silo, TopologyContext context, bool diskBacked)
    {
        var stores = new List<string> { _options.PlatformGrainStorage };
        stores.AddRange(context.Modules.SelectMany(m => m.Needs)
            .Where(n => n.Kind == NeedKind.State && n.Name is not null && n.Name != _options.ClusterGrainStorage && !_reserved.Contains(n.Name))
            .Select(n => n.Name!));
        foreach (var name in stores.Distinct(StringComparer.Ordinal))
        {
            if (diskBacked)
            {
                _ = silo.Services.AddKeyedSingleton<IGrainStorage>(name, (sp, _) =>
                    new LocalFileGrainStorage(LocalProfile.StoreDirectory(context.Home, name), sp.GetService<global::Orleans.Serialization.Serializer>()));
            }
            else
            {
                _ = silo.AddMemoryGrainStorage(name);
            }
        }
    }

    private static string EnvironmentName(string key) => key.Replace(":", "__", StringComparison.Ordinal);
}
