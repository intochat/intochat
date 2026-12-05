using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Hosting;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans;

/// <summary>
/// Everything on this machine (P2-D-09, P2-D-12 revised): localhost clustering on loopback, file grain stores for
/// <c>platform</c> and every module grain store under <c>&lt;Home&gt;/state/files/&lt;name&gt;</c>, a file
/// reminder table, and the machine-key master key.
/// The <c>cluster</c> store is host-bound (BrainLog); until the host registers it, it is <see cref="UnregisteredClusterStorage"/>.
/// </summary>
public sealed class LocalProfile : ITopologyProfile, IRuntimeOptionsHolder
{
    /// <summary>The os HTTP port (os Kernel launch settings).</summary>
    public const int HttpPort = 5310;

    /// <summary>The os container image.</summary>
    public const string Image = "ghcr.io/digitalbrain/os";

    /// <summary>The sandbox container image.</summary>
    public const string SandboxImage = "ghcr.io/digitalbrain/os-sandbox";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<RuntimeOptions, Services> ServicesByOptions = new();

    private readonly RuntimeOptions _options;
    private readonly HashSet<string> _reserved;

    /// <summary>Creates the local topology.</summary>
    /// <param name="options">The runtime's key and store names; null means <see cref="RuntimeOptions.Default"/>.</param>
    public LocalProfile(RuntimeOptions? options = null)
    {
        _options = options ?? RuntimeOptions.Default;
        _reserved = new(StringComparer.OrdinalIgnoreCase) { _options.PlatformGrainStorage };
        Services = ServicesFor(_options);
        Defaults = new Dictionary<string, string?> { [_options.AuthPostureKey] = "Open" };
    }

    /// <inheritdoc />
    public RuntimeOptions Options => _options;

    /// <inheritdoc />
    public Topology Topology => Topology.Local;

    /// <summary>The local bindings, shared by local+cloud.</summary>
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

    /// <inheritdoc />
    public Bindings Bindings => LocalBindings;

    /// <summary>The local process shape with the <see cref="RuntimeOptions.Default"/> environment names.</summary>
    public static Services LocalServices { get; } = ServicesFor(RuntimeOptions.Default);

    /// <summary>The local process shape for <paramref name="options"/>, shared by local+cloud. Equal options give the same instance.</summary>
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

    /// <inheritdoc />
    public Services Services { get; }

    /// <summary>
    /// Below <c>&lt;Home&gt;/settings.json</c>. A local run defaults auth posture to Open, as the AppHost does.
    /// local+cloud shares this dictionary. CloudProfile leaves the auth posture key required.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Defaults { get; }

    /// <summary>The folder of one file grain store.</summary>
    public static string StoreDirectory(StateHome home, string name)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Path.Combine(home.State, "files", name);
    }

    /// <inheritdoc />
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

    /// <inheritdoc />
    public void ConfigureConfiguration(IConfigurationBuilder builder, TopologyContext context)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(context);
        builder.Add(new MachineKeyConfigurationSource(context.Home, context.Configuration, options: _options));
    }

    /// <inheritdoc />
    public void ConfigureSilo(ISiloBuilder silo, TopologyContext context)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(context);
        // Loopback only; the bind key widens the HTTP listener (os BindPolicy), never the silo. No gateway listener unless a gateway
        // port is configured (TopologyContext.NoGateway).
        silo.UseLocalhostClustering(context.SiloPort, context.GatewayPort);

        var stores = new List<string> { _options.PlatformGrainStorage };
        stores.AddRange(context.Modules.SelectMany(m => m.Needs)
            .Where(n => n.Kind == NeedKind.State && n.Name is not null && n.Name != _options.ClusterGrainStorage && !_reserved.Contains(n.Name))
            .Select(n => n.Name!));
        var diskBacked = !string.IsNullOrWhiteSpace(context.Home.State) && Path.IsPathFullyQualified(context.Home.State);
        foreach (var name in stores.Distinct(StringComparer.Ordinal))
        {
            silo.Services.AddKeyedSingleton<IGrainStorage>(name, (sp, _) => diskBacked
                ? new LocalFileGrainStorage(StoreDirectory(context.Home, name), sp.GetService<global::Orleans.Serialization.Serializer>())
                : new LocalMemoryGrainStorage(context.Home.State, name));
        }
        // Replaced by the host-bound registration, which ConfigureTopologySilo runs after this.
        silo.Services.AddKeyedSingleton<IGrainStorage>(_options.ClusterGrainStorage, new UnregisteredClusterStorage());

        silo.AddReminders();
        silo.Services.AddSingleton<IReminderTable>(_ => diskBacked
            ? new FileReminderTable(Path.Combine(context.Home.State, "reminders.json"))
            : MemoryReminderTable.For(context.Home.State));
    }

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services, TopologyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Home.EnsureCreated();
    }

    private static string EnvironmentName(string key) => key.Replace(":", "__", StringComparison.Ordinal);
}
