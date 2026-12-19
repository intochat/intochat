using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.OrleansHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Orleans.Configuration;

namespace IntoChat.OS.Kernel.AspireServer;

public static partial class ServerHostingExtensions
{
    public const string ConfigurationFileKey = "IntoChatOS:ConfigurationFile";
    public const string ConfigurationFileEnvironmentVariable = "IntoChatOS__ConfigurationFile";

    public static readonly TimeSpan ShutdownMargin = TimeSpan.FromSeconds(10);

    private const string ArtCraftPath = "/artcraft";

    internal static readonly string[] CompressedMimeTypes =
        ["application/wasm", "text/javascript", "application/javascript", "text/css", "image/svg+xml", "font/ttf", "font/otf"];

    public static IHostApplicationBuilder AddIntoChatOSServer(this IHostApplicationBuilder builder, Action<IntoChatOSServerBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        var startupTimings = RegisterStartupTimings(builder);
        LoadOptionalConfigurationFile(builder.Configuration);
        _ = builder.AddServiceDefaults();
        ConfigureJsonSerialization(builder);
        ConfigureShutdownTimeout(builder);
        var (definition, modules) = ApplyServerBuilder(builder, configure);
        var neuronModules = BuildNeuronModules(definition, modules);
        ConfigureClusterAndCapabilities(builder, modules, neuronModules);
        ConfigureOrleansSilo(builder, definition, modules, neuronModules, startupTimings);
        ConfigureSandboxAndComputeServices(builder);
        ConfigureHttpInfrastructure(builder);
        startupTimings.MarkConfigurationCompleted();
        return builder;
    }

    public static TimeSpan ShutdownTimeout(TimeSpan? drainDelay, TimeSpan deactivationTimeout)
        => (drainDelay is { } delay && delay > TimeSpan.Zero ? delay + HealthProbes.ServerStop : TimeSpan.Zero) + deactivationTimeout + ShutdownMargin;

    public static int ResolveConfiguredReplicaCount(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (int.TryParse(configuration["IntoChatOS:Kernel:ReplicaCount"], out var explicitCount) && explicitCount > 0)
        {
            return explicitCount;
        }

        var csvReplicas = configuration["IntoChatOS:Kernel:Replicas"] ?? configuration["INTOCHAT_OS_REPLICAS"];
        return !string.IsNullOrWhiteSpace(csvReplicas) ? ParseReplicaCsvCount(csvReplicas) : 1;
    }

    public static void ConfigureSingleSiloMembership(ClusterMembershipOptions membership, bool isDevelopment, bool isLocalhostSingleSilo = false)
        => OrleansHostHostingExtensions.ConfigureSingleSiloMembership(membership, isDevelopment, isLocalhostSingleSilo);

    private static int ParseReplicaCsvCount(string csvReplicas)
    {
        if (int.TryParse(csvReplicas.Trim(), out var parsedCount) && parsedCount > 0)
        {
            return parsedCount;
        }

        var count = csvReplicas
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        return count > 0 ? count : 1;
    }
}
