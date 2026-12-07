using Pulumi;
using Pulumi.AzureNative.App;
using Pulumi.AzureNative.App.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Describes an Azure Files or environment storage volume mount for a Container App.
/// </summary>
/// <param name="VolumeName">Logical volume name inside the container template.</param>
/// <param name="StorageName">Name of the storage registered on the parent Managed Environment.</param>
/// <param name="MountPath">Container filesystem path where the volume is mounted.</param>
public sealed record ContainerVolumeMount(
    string VolumeName,
    string StorageName,
    string MountPath);

/// <summary>
/// Declarative custom domain SNI TLS binding for an Azure Container App ingress.
/// </summary>
/// <param name="Hostname">Custom domain FQDN (e.g. <c>app.example.com</c>).</param>
/// <param name="CertificateId">Optional Managed Environment Certificate resource ID; when set, binds with <see cref="BindingType.SniEnabled"/>.</param>
public sealed record ContainerCustomDomain(
    Input<string> Hostname,
    Input<string>? CertificateId = null);

/// <summary>
/// Declarative specification for creating a <see cref="ContainerApp"/> via <see cref="ContainerAppFactory"/>.
/// </summary>
public sealed record ContainerAppDefinition
{
    /// <summary>Pulumi logical resource name.</summary>
    public required string LogicalName { get; init; }

    /// <summary>Azure Container App resource name.</summary>
    public required string AppName { get; init; }

    /// <summary>Deployment role (e.g. <c>os</c>, <c>sandbox</c>, <c>devbox</c>, <c>cloud</c>) used to filter scoped secrets.</summary>
    public required string Role { get; init; }

    /// <summary>Container image reference.</summary>
    public required Input<string> Image { get; init; }

    /// <summary>Allocated vCPU cores (defaults to <c>0.5</c>; DevBox supports up to <c>2.0</c>).</summary>
    public double Cpu { get; init; } = 0.5;

    /// <summary>Allocated memory string (defaults to <c>1Gi</c>; DevBox supports up to <c>4Gi</c>).</summary>
    public string Memory { get; init; } = "1Gi";

    /// <summary>Minimum replica count (<c>0</c> enables scale-to-zero).</summary>
    public int MinReplicas { get; init; } = 1;

    /// <summary>Maximum replica count.</summary>
    public int MaxReplicas { get; init; } = 1;

    /// <summary>Workload tier name on the parent Managed Environment.</summary>
    public string WorkloadProfileName { get; init; } = ContainerAppsEnvironmentFactory.DefaultConsumptionProfileName;

    /// <summary>Optional container entrypoint override.</summary>
    public IReadOnlyList<string>? Command { get; init; }

    /// <summary>Optional container entrypoint arguments.</summary>
    public IReadOnlyList<string>? Args { get; init; }

    /// <summary>Plain environment variables injected into the container.</summary>
    public IReadOnlyDictionary<string, Input<string>>? EnvironmentVariables { get; init; }

    /// <summary>Key Vault secret references, filtered strictly by <see cref="IntegrationSecretFilter"/> for <see cref="Role"/>.</summary>
    public IReadOnlyList<ContainerSecretReference>? SecretReferences { get; init; }

    /// <summary>Volume mounts attached from the parent Managed Environment.</summary>
    public IReadOnlyList<ContainerVolumeMount>? VolumeMounts { get; init; }

    /// <summary>Whether HTTP ingress is enabled on this Container App.</summary>
    public bool IngressEnabled { get; init; }

    /// <summary>Whether ingress is externally reachable (ignored when <see cref="IngressEnabled"/> is <see langword="false"/>).</summary>
    public bool ExternalIngress { get; init; } = true;

    /// <summary>Target container port exposed via ingress.</summary>
    public int TargetPort { get; init; } = 8080;

    /// <summary>Optional ACR login server pulled via the Container App's managed identity.</summary>
    public Input<string>? RegistryServer { get; init; }

    /// <summary>Optional custom domain SNI bindings attached to the Container App ingress.</summary>
    public IReadOnlyList<ContainerCustomDomain>? CustomDomains { get; init; }

    /// <summary>Optional Azure resource tags.</summary>
    public IReadOnlyDictionary<string, string>? Tags { get; init; }
}

/// <summary>
/// Typed factory for Azure Container Apps with strict role-scoped secret filtering,
/// managed identity ACR pulls, scale-to-zero support, and ingress FQDN projection.
/// </summary>
public static class ContainerAppFactory
{
    /// <summary>
    /// Creates an Azure <see cref="ContainerApp"/> from a <see cref="ContainerAppDefinition"/>,
    /// filtering Key Vault secret references strictly through <see cref="IntegrationSecretFilter"/>.
    /// </summary>
    public static ContainerApp Create(
        Input<string> resourceGroupName,
        Input<string> location,
        Input<string> managedEnvironmentId,
        Input<string> userAssignedIdentityId,
        ContainerAppDefinition definition,
        CustomResourceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(managedEnvironmentId);
        ArgumentNullException.ThrowIfNull(userAssignedIdentityId);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.LogicalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.AppName);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Role);
        ArgumentNullException.ThrowIfNull(definition.Image);

        var allowedSecrets = definition.SecretReferences is { Count: > 0 }
            ? IntegrationSecretFilter.FilterSecrets(definition.SecretReferences, definition.Role)
            : [];

        var secretArgs = new InputList<SecretArgs>();
        var envArgs = new InputList<EnvironmentVarArgs>();

        if (definition.EnvironmentVariables is not null)
        {
            foreach (var (name, value) in definition.EnvironmentVariables)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    envArgs.Add(new EnvironmentVarArgs
                    {
                        Name = name,
                        Value = value,
                    });
                }
            }
        }

        foreach (var secretRef in allowedSecrets)
        {
            secretArgs.Add(new SecretArgs
            {
                Name = secretRef.SecretName,
                KeyVaultUrl = secretRef.VaultSecretUri,
                Identity = secretRef.IdentityId ?? userAssignedIdentityId,
            });

            envArgs.Add(new EnvironmentVarArgs
            {
                Name = secretRef.EnvVarName,
                SecretRef = secretRef.SecretName,
            });
        }

        var volumes = new InputList<VolumeArgs>();
        var volumeMounts = new InputList<VolumeMountArgs>();
        if (definition.VolumeMounts is not null)
        {
            foreach (var mount in definition.VolumeMounts)
            {
                volumes.Add(new VolumeArgs
                {
                    Name = mount.VolumeName,
                    StorageType = StorageType.AzureFile,
                    StorageName = mount.StorageName,
                });

                volumeMounts.Add(new VolumeMountArgs
                {
                    VolumeName = mount.VolumeName,
                    MountPath = mount.MountPath,
                });
            }
        }

        var containerArgs = new ContainerArgs
        {
            Name = definition.Role.Trim().ToLowerInvariant(),
            Image = definition.Image,
            Resources = new ContainerResourcesArgs
            {
                Cpu = definition.Cpu,
                Memory = definition.Memory,
            },
            Env = envArgs,
            VolumeMounts = volumeMounts,
        };

        if (definition.Command is { Count: > 0 })
        {
            foreach (var part in definition.Command)
            {
                containerArgs.Command.Add(part);
            }
        }

        if (definition.Args is { Count: > 0 })
        {
            foreach (var arg in definition.Args)
            {
                containerArgs.Args.Add(arg);
            }
        }

        var configurationArgs = new ConfigurationArgs
        {
            Secrets = secretArgs,
        };

        if (definition.IngressEnabled)
        {
            var customDomains = new InputList<CustomDomainArgs>();
            if (definition.CustomDomains is { Count: > 0 })
            {
                foreach (var customDomain in definition.CustomDomains)
                {
                    customDomains.Add(new CustomDomainArgs
                    {
                        Name = customDomain.Hostname,
                        BindingType = customDomain.CertificateId is null ? BindingType.Disabled : BindingType.SniEnabled,
                        CertificateId = customDomain.CertificateId,
                    });
                }
            }

            configurationArgs.Ingress = new IngressArgs
            {
                External = definition.ExternalIngress,
                TargetPort = definition.TargetPort,
                AllowInsecure = false,
                CustomDomains = customDomains,
            };
        }

        if (definition.RegistryServer is not null)
        {
            configurationArgs.Registries.Add(new RegistryCredentialsArgs
            {
                Server = definition.RegistryServer,
                Identity = userAssignedIdentityId,
            });
        }

        return new ContainerApp(
            definition.LogicalName,
            new ContainerAppArgs
            {
                ResourceGroupName = resourceGroupName,
                Location = location,
                ContainerAppName = definition.AppName,
                ManagedEnvironmentId = managedEnvironmentId,
                WorkloadProfileName = definition.WorkloadProfileName,
                Identity = new ManagedServiceIdentityArgs
                {
                    Type = ManagedServiceIdentityType.UserAssigned,
                    UserAssignedIdentities =
                    {
                        userAssignedIdentityId,
                    },
                },
                Configuration = configurationArgs,
                Template = new TemplateArgs
                {
                    Containers =
                    {
                        containerArgs,
                    },
                    Volumes = volumes,
                    Scale = new ScaleArgs
                    {
                        MinReplicas = definition.MinReplicas,
                        MaxReplicas = definition.MaxReplicas,
                    },
                },
                Tags = ResourceTagHelper.ToInputMap(definition.Tags),
            },
            options);
    }

    /// <summary>
    /// Creates a scale-to-zero (<c>minReplicas: 0</c>, <c>2.0 vCPU / 4Gi</c>) DevBox definition
    /// backed by a persistent Azure Files mount.
    /// </summary>
    public static ContainerAppDefinition CreateDevBoxDefinition(
        DeploymentNaming naming,
        Input<string> image,
        string storageName = StorageAccountFactory.DefaultWorkspacesShareName,
        string mountPath = "/workspaces",
        Input<string>? registryServer = null,
        IReadOnlyList<ContainerSecretReference>? secretReferences = null,
        IReadOnlyDictionary<string, Input<string>>? environmentVariables = null,
        IReadOnlyDictionary<string, string>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(naming);
        ArgumentNullException.ThrowIfNull(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageName);
        ArgumentException.ThrowIfNullOrWhiteSpace(mountPath);

        return new ContainerAppDefinition
        {
            LogicalName = "container-app-devbox",
            AppName = naming.ContainerAppName("devbox"),
            Role = "devbox",
            Image = image,
            Cpu = 2.0,
            Memory = "4Gi",
            MinReplicas = 0,
            MaxReplicas = 1,
            IngressEnabled = true,
            ExternalIngress = false,
            TargetPort = 8080,
            RegistryServer = registryServer,
            SecretReferences = secretReferences,
            EnvironmentVariables = environmentVariables,
            VolumeMounts =
            [
                new ContainerVolumeMount("workspaces-volume", storageName, mountPath),
            ],
            Tags = tags,
        };
    }

    /// <summary>
    /// Projects the ingress FQDN of a provisioned <see cref="ContainerApp"/> (or empty string if ingress is disabled).
    /// </summary>
    public static Output<string> GetFqdn(ContainerApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Configuration.Apply(static config => config?.Ingress?.Fqdn ?? string.Empty);
    }
}
