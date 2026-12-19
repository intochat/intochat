using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Orleans;

public sealed record RuntimeOptions
{
    public string TopologyKey { get; init; } = "DigitalBrain:Topology";

    public string HomeKey { get; init; } = "DigitalBrain:Home";

    public string BindKey { get; init; } = "DigitalBrain:Bind";

    public string CloudStorageKey { get; init; } = "DigitalBrain:Cloud:Storage";

    public string CloudKeyVaultKey { get; init; } = "DigitalBrain:Cloud:KeyVault";

    public string CloudServerAddressKey { get; init; } = "DigitalBrain:Cloud:ServerAddress";

    public string MasterKeyKey { get; init; } = "DigitalBrain:MasterKey";

    public string CloudSectionPrefix { get; init; } = "DigitalBrain:Cloud:";

    public string SignallingSection { get; init; } = "DigitalBrain:Signalling";

    public string RetentionSection { get; init; } = "DigitalBrain:Signalling:Retention";

    public string DefaultHomeDirectoryName { get; init; } = ".digitalbrain";

    public string AuthPostureKey { get; init; } = "DigitalBrain:Auth:Posture";

    public string? OsImage { get; init; }

    public string? SandboxImage { get; init; }

    public string PlatformGrainStorage { get; init; } = "platform";

    public string ClusterGrainStorage { get; init; } = "cluster";

    public string GrainStateContainer { get; init; } = "brain-state";

    public string CustodyConfigurationKey { get; init; } = "DigitalBrain:Platform:Storage:Custody";

    public string BareMetalTopologyValue { get; init; } = "bare-metal";

    public bool AllowLocalCloudStorage { get; init; }

    public static RuntimeOptions Default { get; } = new();

    public static RuntimeOptions Resolve(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetService<RuntimeOptions>() ?? Default;
    }

    public static RuntimeOptions Resolve(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return From(services);
    }

    internal static RuntimeOptions From(IServiceProvider services) => Resolve(services);

    internal static RuntimeOptions From(IServiceCollection services)
        => services.LastOrDefault(d => d.ServiceType == typeof(RuntimeOptions) && !d.IsKeyedService)?.ImplementationInstance as RuntimeOptions
            ?? Default;
}
