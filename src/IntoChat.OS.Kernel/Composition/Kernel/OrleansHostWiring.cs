using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Kernel.Composition;
using IntoChat.OS.Kernel.Composition.Cluster;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using IntoChat.OS.Host.Cluster;

namespace IntoChat.OS.Kernel.Composition.Kernel;

// The Orleans host wiring the former Microsoft/Orleans module carried (06-02, R4-12): the cloud topology implementation,
// the deployment's grain-state container on cloud, and the legacy cluster neuron's membership feed until 06-03 moves it.
public static class OrleansHostWiring
{
    // The cloud topology comes from DigitalBrain.Runtime.Orleans.Azure, which only the composition references. The production
    // path never replaces the Key Vault source (T-03-59).
    public static IReadOnlyList<DigitalBrain.Runtime.Orleans.ITopologyProfile> TopologyProfiles { get; } =
        [new DigitalBrain.Runtime.Orleans.Azure.CloudProfile(OsRuntimeOptions.Value, null)];

    public static void ConfigureServices(IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(OsRuntimeOptions.Value);
        SovereignStorageHosting.ConfigureSovereignOrleansStores(services, configuration);
        if (services.Any(descriptor => !descriptor.IsKeyedService && descriptor.ImplementationInstance is
            DigitalBrain.Runtime.Orleans.ITopologyProfile { Topology: DigitalBrain.Runtime.Orleans.Topology.Local or DigitalBrain.Runtime.Orleans.Topology.LocalCloud or DigitalBrain.Runtime.Orleans.Topology.BareMetal }))
        {
            services.TryAddSingleton<Operations.ILocalProcessProbe, Operations.SystemLocalProcessProbe>();
            services.TryAddSingleton<DigitalBrain.Operations.IOperationDriverLifetime>(provider =>
                new Operations.LocalOperationDriverLifetime(provider.GetService<DigitalBrain.Identity.Local.Machine.MachineId>(),
                    provider.GetRequiredService<Operations.ILocalProcessProbe>(),
                    provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<Operations.LocalOperationDriverLifetime>>()));
        }
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IClusterMembershipFeed, ClusterMembershipFeed>();
        services.AddOptions<Orleans.Hosting.ReminderOptions>().Configure<Microsoft.Extensions.Configuration.IConfiguration>((options, configuration) =>
        {
            var period = configuration.GetValue<TimeSpan?>(IntoChat.OS.Modules.Time.TimeModule.MinimumReminderPeriodKey);
            if (period is { } value && value > TimeSpan.Zero) { options.MinimumReminderPeriod = value; }
        });
    }
}
