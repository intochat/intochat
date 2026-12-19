using Pulumi;
using Pulumi.AzureNative.App;

namespace DigitalBrain.Deployment.Pulumi;

public sealed record ContainerVolumeMount(string VolumeName, string StorageName, string MountPath);

public sealed record ContainerCustomDomain(Input<string> Hostname, Input<string>? CertificateId = null);

public sealed record ContainerAppDefinition
{
    public required string LogicalName { get; init; }
    public required string AppName { get; init; }
    public required string Role { get; init; }
    public required Input<string> Image { get; init; }
    public double Cpu { get; init; } = 0.5;
    public string Memory { get; init; } = "1Gi";
    public int MinReplicas { get; init; } = 1;
    public int MaxReplicas { get; init; } = 1;
    public string WorkloadProfileName { get; init; } = ContainerAppsEnvironmentFactory.DefaultConsumptionProfileName;
    public IReadOnlyList<string>? Command { get; init; }
    public IReadOnlyList<string>? Args { get; init; }
    public IReadOnlyDictionary<string, Input<string>>? EnvironmentVariables { get; init; }
    public IReadOnlyList<ContainerSecretReference>? SecretReferences { get; init; }
    public IReadOnlyList<ContainerVolumeMount>? VolumeMounts { get; init; }
    public bool IngressEnabled { get; init; }
    public bool ExternalIngress { get; init; } = true;
    public int TargetPort { get; init; } = 8080;
    public Input<string>? RegistryServer { get; init; }
    public IReadOnlyList<ContainerCustomDomain>? CustomDomains { get; init; }
    public IReadOnlyDictionary<string, string>? Tags { get; init; }
}
