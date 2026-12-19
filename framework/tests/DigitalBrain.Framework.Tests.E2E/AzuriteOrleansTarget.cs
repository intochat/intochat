using System.Globalization;
using System.Net;
using System.Net.Sockets;
using DigitalBrain.Hosting;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Azure;
using DigitalBrain.Runtime.Orleans.Azure.Tests.Integration;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Conformance.Host;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DigitalBrain.Framework.Tests.E2E;

public sealed class AzuriteOrleansTarget(AzuriteFixture azurite) : OrleansFrameworkTarget
{
    public const string TargetName = "azurite-orleans";

    public override string Name => TargetName;

    public override async Task<IInProcessHost> Start(CancellationToken ct) => await Started(new CloudHost(azurite.Require(), null, null, null), ct);

    public override async Task<RunningTarget> StartHost(FrameworkHostOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        var clock = new OffsetClock();
        var host = await Started(new CloudHost(azurite.Require(), [typeof(FrameworkModule)], OrleansRun.Configuration(options), OrleansRun.ClockServices(clock)), ct);
        return OrleansRun.Started(host, options, clock);
    }

    private static async Task<IInProcessHost> Started(CloudHost host, CancellationToken ct)
    {
        try { await host.Start(ct); }
        catch
        {
            await host.DisposeAsync();
            throw;
        }
        return host;
    }

    private sealed class CloudHost(
        string storage,
        IReadOnlyList<Type>? modules,
        IReadOnlyDictionary<string, string?>? configuration,
        Action<IServiceCollection>? configureServices) : IInProcessHost
    {
        private const string MasterKey = "e2e-master-key-from-the-in-memory-vault";
        private readonly string _clusterId = "e2e" + Guid.NewGuid().ToString("N")[..12];
        private IHost? _host;

        public IServiceProvider Services => (_host ?? throw new ObjectDisposedException(nameof(CloudHost))).Services;

        public string Home { get; } = Path.Combine(Path.GetTempPath(), "db-e2e-" + Guid.NewGuid().ToString("N"));

        public async Task Start(CancellationToken ct)
        {
            _host = Build();
            await _host.StartAsync(ct);
        }

        public async Task Restart(CancellationToken ct)
        {
            await Stop(ct);
            await Start(ct);
        }

        public async ValueTask DisposeAsync()
        {
            await Stop(CancellationToken.None);
            TempDirectory.DeleteIfPresent(Home);
        }

        private async Task Stop(CancellationToken ct)
        {
            if (_host is null) { return; }
            var host = _host;
            _host = null;
            try { await host.StopAsync(ct); }
            finally { host.Dispose(); }
        }

        private IHost Build()
        {
            var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
            var values = new Dictionary<string, string?>
            {
                [RuntimeOptions.Default.TopologyKey] = "cloud",
                [RuntimeOptions.Default.HomeKey] = Home,
                [RuntimeOptions.Default.CloudStorageKey] = storage,
                [TopologyContext.SiloPortKey] = FreePort().ToString(CultureInfo.InvariantCulture),
            };
            if (modules is null) { values[RuntimeOptions.Default.CloudKeyVaultKey] = "https://e2e-vault.vault.azure.net/"; }
            foreach (var (key, value) in configuration ?? new Dictionary<string, string?>()) { values[key] = value; }
            builder.Configuration.AddInMemoryCollection(values);
            ConfigureCloud(builder);
            builder.UseOrleans(silo =>
            {
                silo.ConfigureTopologySilo();
                silo.Configure<Orleans.Configuration.ClusterOptions>(o => { o.ClusterId = _clusterId; o.ServiceId = _clusterId; });
                silo.Configure<Orleans.Configuration.EndpointOptions>(o => o.AdvertisedIPAddress = IPAddress.Loopback);
                configureServices?.Invoke(silo.Services);
            });
            return builder.Build();
        }

        private void ConfigureCloud(HostApplicationBuilder builder)
        {
            if (modules is null)
            {
                builder.UseClusterStore(_ => { });
                var cloud = new CloudProfile((config, _) => config.AddInMemoryCollection(
                    new Dictionary<string, string?> { [RuntimeOptions.Default.MasterKeyKey] = MasterKey }));
                builder.UseTopology([], [], cloud);
            }
            else
            {
                builder.UseClusterStore(new BrainStorageRegistration([.. modules.Select(module => module.Assembly).Distinct()]));
                builder.UseModuleTopology(modules, [], new CloudProfile());
            }
        }

        private static int FreePort()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }
}
