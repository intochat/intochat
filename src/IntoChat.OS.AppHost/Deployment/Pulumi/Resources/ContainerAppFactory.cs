using Pulumi;
using Pulumi.AzureNative.App;
using Pulumi.AzureNative.App.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

public static class ContainerAppFactory
{
    public static ContainerApp Create(Input<string> resourceGroupName, Input<string> location, Input<string> managedEnvironmentId, Input<string> userAssignedIdentityId, ContainerAppDefinition definition, CustomResourceOptions? options = null)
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

        var (secretArgs, envArgs) = BuildSecretsAndEnv(definition, userAssignedIdentityId);
        var (volumes, volumeMounts) = BuildVolumes(definition.VolumeMounts);
        var containerArgs = BuildContainer(definition, envArgs, volumeMounts);
        var configurationArgs = BuildConfiguration(definition, userAssignedIdentityId, secretArgs);
        return new ContainerApp(definition.LogicalName, new ContainerAppArgs
        {
            ResourceGroupName = resourceGroupName,
            Location = location,
            ContainerAppName = definition.AppName,
            ManagedEnvironmentId = managedEnvironmentId,
            WorkloadProfileName = definition.WorkloadProfileName,
            Identity = new ManagedServiceIdentityArgs { Type = ManagedServiceIdentityType.UserAssigned, UserAssignedIdentities = { userAssignedIdentityId } },
            Configuration = configurationArgs,
            Template = new TemplateArgs { Containers = { containerArgs }, Volumes = volumes, Scale = new ScaleArgs { MinReplicas = definition.MinReplicas, MaxReplicas = definition.MaxReplicas } },
            Tags = ResourceTagHelper.ToInputMap(definition.Tags),
        }, options);
    }

    public static ContainerAppDefinition CreateDevBoxDefinition(DeploymentNaming naming, Input<string> image, string storageName = StorageAccountFactory.DefaultWorkspacesShareName, string mountPath = "/workspaces", Input<string>? registryServer = null, IReadOnlyList<ContainerSecretReference>? secretReferences = null, IReadOnlyDictionary<string, Input<string>>? environmentVariables = null, IReadOnlyDictionary<string, string>? tags = null)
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
            VolumeMounts = [new ContainerVolumeMount("workspaces-volume", storageName, mountPath)],
            Tags = tags,
        };
    }

    public static Output<string> GetFqdn(ContainerApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Configuration.Apply(static config => config?.Ingress?.Fqdn ?? string.Empty);
    }

    private static (InputList<SecretArgs> Secrets, InputList<EnvironmentVarArgs> Env) BuildSecretsAndEnv(ContainerAppDefinition definition, Input<string> userAssignedIdentityId)
    {
        var secretArgs = new InputList<SecretArgs>();
        var envArgs = new InputList<EnvironmentVarArgs>();
        if (definition.EnvironmentVariables is not null)
        {
            foreach (var (name, value) in definition.EnvironmentVariables)
            {
                if (!string.IsNullOrWhiteSpace(name)) { envArgs.Add(new EnvironmentVarArgs { Name = name, Value = value }); }
            }
        }
        var allowedSecrets = definition.SecretReferences is { Count: > 0 } ? IntegrationSecretFilter.FilterSecrets(definition.SecretReferences, definition.Role) : [];
        foreach (var secretRef in allowedSecrets)
        {
            secretArgs.Add(new SecretArgs { Name = secretRef.SecretName, KeyVaultUrl = secretRef.VaultSecretUri, Identity = secretRef.IdentityId ?? userAssignedIdentityId });
            envArgs.Add(new EnvironmentVarArgs { Name = secretRef.EnvVarName, SecretRef = secretRef.SecretName });
        }
        return (secretArgs, envArgs);
    }

    private static (InputList<VolumeArgs> Volumes, InputList<VolumeMountArgs> Mounts) BuildVolumes(IReadOnlyList<ContainerVolumeMount>? mounts)
    {
        var volumes = new InputList<VolumeArgs>();
        var volumeMounts = new InputList<VolumeMountArgs>();
        if (mounts is null) { return (volumes, volumeMounts); }
        foreach (var mount in mounts)
        {
            volumes.Add(new VolumeArgs { Name = mount.VolumeName, StorageType = StorageType.AzureFile, StorageName = mount.StorageName });
            volumeMounts.Add(new VolumeMountArgs { VolumeName = mount.VolumeName, MountPath = mount.MountPath });
        }
        return (volumes, volumeMounts);
    }

    private static ContainerArgs BuildContainer(ContainerAppDefinition definition, InputList<EnvironmentVarArgs> envArgs, InputList<VolumeMountArgs> volumeMounts)
    {
        var containerArgs = new ContainerArgs
        {
            Name = definition.Role.Trim().ToLowerInvariant(),
            Image = definition.Image,
            Resources = new ContainerResourcesArgs { Cpu = definition.Cpu, Memory = definition.Memory },
            Env = envArgs,
            VolumeMounts = volumeMounts,
        };
        if (definition.Command is { Count: > 0 }) { foreach (var part in definition.Command) { containerArgs.Command.Add(part); } }
        if (definition.Args is { Count: > 0 }) { foreach (var arg in definition.Args) { containerArgs.Args.Add(arg); } }
        return containerArgs;
    }

    private static ConfigurationArgs BuildConfiguration(ContainerAppDefinition definition, Input<string> userAssignedIdentityId, InputList<SecretArgs> secretArgs)
    {
        var configurationArgs = new ConfigurationArgs { Secrets = secretArgs };
        if (definition.IngressEnabled)
        {
            var customDomains = new InputList<CustomDomainArgs>();
            if (definition.CustomDomains is { Count: > 0 })
            {
                foreach (var customDomain in definition.CustomDomains)
                {
                    customDomains.Add(new CustomDomainArgs { Name = customDomain.Hostname, BindingType = customDomain.CertificateId is null ? BindingType.Disabled : BindingType.SniEnabled, CertificateId = customDomain.CertificateId });
                }
            }
            configurationArgs.Ingress = new IngressArgs { External = definition.ExternalIngress, TargetPort = definition.TargetPort, AllowInsecure = false, CustomDomains = customDomains };
        }
        if (definition.RegistryServer is not null)
        {
            configurationArgs.Registries.Add(new RegistryCredentialsArgs { Server = definition.RegistryServer, Identity = userAssignedIdentityId });
        }
        return configurationArgs;
    }
}
