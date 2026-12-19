using System.Collections.Concurrent;
using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Hosting;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans;

public sealed class LocalProfile : ITopologyProfile, IRuntimeOptionsHolder
{
    public const int HttpPort = 5310;
    public const string Image = "ghcr.io/digitalbrain/os";
    public const string SandboxImage = "ghcr.io/digitalbrain/os-sandbox";

    private static readonly ConcurrentDictionary<RuntimeOptions, Services> ServicesByOptions = new();
    private readonly RuntimeOptions _options;
    private readonly HashSet<string> _reserved;

    public LocalProfile(RuntimeOptions? options = null)
    {
        _options = options ?? RuntimeOptions.Default;
        _reserved = new(StringComparer.OrdinalIgnoreCase) { _options.PlatformGrainStorage };
        Services = ServicesFor(_options);
        Defaults = new Dictionary<string, string?> { [_options.AuthPostureKey] = "Open" };
    }

    public RuntimeOptions Options => _options;
    public Topology Topology => Topology.Local;

    public static Bindings LocalBindings { get; } = new(
        ClusteringBinding.Localhost,
        GrainStoreBinding.File,
        RemindersBinding.File,
        SecretsBinding.MachineKey,
        HttpBinding.Direct,
        SandboxBinding.LocalContainer,
        ModelBinding.ConfiguredEndpoint,
        UiBinding.LocalWeb)
    { ClusterStore = ClusterStoreBinding.HostBound };

    public Bindings Bindings => LocalBindings;
    public static Services LocalServices { get; } = ServicesFor(RuntimeOptions.Default);

    public static Services ServicesFor(RuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ServicesByOptions.GetOrAdd(options, static o => Build(o));
    }

    private static Services Build(RuntimeOptions options)
        => new(
            [
                new ServiceProcess("os", options.OsImage, [TopologyContext.DefaultSiloPort, HttpPort], ["<Home>"],
                    [EnvironmentName(options.TopologyKey), EnvironmentName(options.HomeKey)]),
                new ServiceProcess("os-sandbox", options.SandboxImage, [], [], []),
            ],
            []);

    public Services Services { get; }
    public IReadOnlyDictionary<string, string?> Defaults { get; }

    public static string StoreDirectory(StateHome home, string name)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Path.Combine(home.State, "files", name);
    }

    public IEnumerable<TopologyIssue> Validate(IConfiguration configuration, IReadOnlyList<ModuleManifest> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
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
        _ = silo.UseLocalhostClustering(context.SiloPort, context.GatewayPort);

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
                    new LocalFileGrainStorage(StoreDirectory(context.Home, name), sp.GetService<global::Orleans.Serialization.Serializer>()));
            }
            else
            {
                _ = silo.AddMemoryGrainStorage(name);
            }
        }
    }

    private static string EnvironmentName(string key) => key.Replace(":", "__", StringComparison.Ordinal);
}
