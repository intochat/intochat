using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Kernel.Composition;
using IntoChat.OS.Kernel.Composition.Cluster;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using IntoChat.OS.Host.Cluster;

namespace IntoChat.OS.Kernel.Composition.Kernel;

public static class OrleansHostWiring
{
    public static IReadOnlyList<DigitalBrain.Runtime.Orleans.ITopologyProfile> TopologyProfiles { get; } = [];

    public static void ConfigureServices(IServiceCollection services, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        SovereignStorageHosting.ConfigureSovereignOrleansStores(services, configuration);
        services.TryAddSingleton<Operations.ILocalProcessProbe, Operations.SystemLocalProcessProbe>();
        services.TryAddSingleton<DigitalBrain.Operations.IOperationDriverLifetime>(provider =>
            new Operations.LocalOperationDriverLifetime(provider.GetService<DigitalBrain.Identity.Local.Machine.MachineId>(),
                provider.GetRequiredService<Operations.ILocalProcessProbe>(),
                provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<Operations.LocalOperationDriverLifetime>>()));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IClusterMembershipFeed, ClusterMembershipFeed>();
        services.AddOptions<Orleans.Hosting.ReminderOptions>().Configure<Microsoft.Extensions.Configuration.IConfiguration>((options, configuration) =>
        {
            var period = configuration.GetValue<TimeSpan?>(IntoChat.OS.Modules.Time.TimeModule.MinimumReminderPeriodKey);
            if (period is { } value && value > TimeSpan.Zero) { options.MinimumReminderPeriod = value; }
        });
    }
}
