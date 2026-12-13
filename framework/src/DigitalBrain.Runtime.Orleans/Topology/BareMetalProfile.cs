using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans;

/// <summary>
/// Bare-metal single-silo appliance topology: localhost clustering with <see cref="TopologyContext.NoGateway"/> enforced,
/// byte-compatible file grain stores and reminders under <c>&lt;Home&gt;/state</c>, hardware-backed secret custody,
/// Unix Domain Socket edge, confined process sandboxes, jailed local model execution, and direct native DRM UI.
/// </summary>
public sealed class BareMetalProfile : ITopologyProfile, IRuntimeOptionsHolder
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<RuntimeOptions, Services> ServicesByOptions = new();

    private readonly RuntimeOptions _options;
    private readonly HashSet<string> _reserved;

    /// <summary>Creates the bare-metal appliance topology.</summary>
    /// <param name="options">The runtime's key and store names; null means <see cref="RuntimeOptions.Default"/>.</param>
    public BareMetalProfile(RuntimeOptions? options = null)
    {
        _options = options ?? RuntimeOptions.Default;
        _reserved = new(StringComparer.OrdinalIgnoreCase) { _options.PlatformGrainStorage };
        Services = ServicesFor(_options);
        Defaults = new Dictionary<string, string?> { [_options.AuthPostureKey] = "Open" };
    }

    /// <inheritdoc />
    public RuntimeOptions Options => _options;

    /// <inheritdoc />
    public Topology Topology => Topology.BareMetal;

    /// <summary>The bare-metal appliance bindings.</summary>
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

    /// <inheritdoc />
    public Bindings Bindings => BareMetalBindings;

    /// <summary>The bare-metal process shape for <paramref name="options"/>.</summary>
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

    /// <inheritdoc />
    public Services Services { get; }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string?> Defaults { get; }

    /// <inheritdoc />
    public IEnumerable<TopologyIssue> Validate(IConfiguration configuration, IReadOnlyList<ModuleManifest> modules)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(modules);

        var gatewayPort = configuration.GetValue(TopologyContext.GatewayPortKey, TopologyContext.NoGateway);
        if (gatewayPort != TopologyContext.NoGateway)
        {
            yield return new TopologyIssue(
                TopologyContext.GatewayPortKey,
                "must be 0 (NoGateway) on a bare-metal single-silo host; external cluster clients are forbidden.");
        }

        foreach (var module in modules)
        {
            foreach (var need in module.Needs.Where(n => n.Kind == NeedKind.State && n.Name is not null && _reserved.Contains(n.Name)))
            {
                yield return new TopologyIssue(
                    $"module {module.Id ?? "(unnamed)"}",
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
        if (context.GatewayPort != TopologyContext.NoGateway)
        {
            throw new InvalidOperationException($"{TopologyContext.GatewayPortKey} must be {TopologyContext.NoGateway} on a bare-metal single-silo host.");
        }

        silo.UseLocalhostClustering(context.SiloPort, TopologyContext.NoGateway);

        var stores = new List<string> { _options.PlatformGrainStorage };
        stores.AddRange(context.Modules.SelectMany(m => m.Needs)
            .Where(n => n.Kind == NeedKind.State && n.Name is not null && n.Name != _options.ClusterGrainStorage && !_reserved.Contains(n.Name))
            .Select(n => n.Name!));
        var diskBacked = !string.IsNullOrWhiteSpace(context.Home.State) && Path.IsPathFullyQualified(context.Home.State);
        foreach (var name in stores.Distinct(StringComparer.Ordinal))
        {
            silo.Services.AddKeyedSingleton<IGrainStorage>(name, (sp, _) => diskBacked
                ? new LocalFileGrainStorage(LocalProfile.StoreDirectory(context.Home, name), sp.GetService<global::Orleans.Serialization.Serializer>())
                : new LocalMemoryGrainStorage(context.Home.State, name));
        }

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
