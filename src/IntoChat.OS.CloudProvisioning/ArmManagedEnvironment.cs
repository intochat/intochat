using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.ResourceManager.AppContainers;
using Azure.ResourceManager.AppContainers.Models;
using Azure.ResourceManager.OperationalInsights;
using Azure.ResourceManager.Resources;
using Azure.ResourceManager.Storage;

namespace IntoChat.OS.Modules.Microsoft.Azure;

internal static class ArmManagedEnvironment
{
    public static async Task<ResourceRef> EnsureEnvironment(
        ResourceGroupResource rg,
        ManagedEnvironmentSpec spec,
        AzureLocation location,
        CancellationToken ct)
    {
        var workspace = (await rg.GetOperationalInsightsWorkspaceAsync(spec.LogWorkspace, ct)).Value;
        var keys = (await workspace.GetSharedKeysAsync(ct)).Value;
        var data = BuildEnvironmentData(spec, workspace.Data.CustomerId?.ToString(), keys.PrimarySharedKey, location);
        ArmAzure.ApplyTags(spec, data.Tags);
        var made = await rg.GetContainerAppManagedEnvironments().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, data, ct);
        await EnsureEnvironmentStoragesAsync(rg, made.Value, spec.Storages, ct);
        return ArmAzure.Ref(made.Value.Id, spec, spec.Name);
    }

    public static bool SameTemplate(JsonElement desired, JsonElement current)
        => desired.TryGetProperty("properties", out var dp) && dp.TryGetProperty("template", out var dt)
            && current.TryGetProperty("properties", out var cp) && cp.TryGetProperty("template", out var ct)
            && MatchesDesired(dt, ct);

    public static bool MatchesDesired(JsonElement desired, JsonElement current)
    {
        if (desired.ValueKind != current.ValueKind)
        {
            return false;
        }

        return desired.ValueKind switch
        {
            JsonValueKind.Object => desired.EnumerateObject().All(p => current.TryGetProperty(p.Name, out var v) && MatchesDesired(p.Value, v))
                && current.EnumerateObject().All(p => !IsManagedCollection(p.Name) || desired.TryGetProperty(p.Name, out _) || p.Value.ValueKind != JsonValueKind.Array || p.Value.GetArrayLength() == 0),
            JsonValueKind.Array => desired.GetArrayLength() == current.GetArrayLength() && desired.EnumerateArray().Zip(current.EnumerateArray()).All(pair => MatchesDesired(pair.First, pair.Second)),
            _ => JsonElement.DeepEquals(desired, current),
        };
    }

    private static ContainerAppManagedEnvironmentData BuildEnvironmentData(
        ManagedEnvironmentSpec spec,
        string? customerId,
        string? sharedKey,
        AzureLocation location)
    {
        var data = new ContainerAppManagedEnvironmentData(location)
        {
            AppLogsConfiguration = new ContainerAppLogsConfiguration
            {
                Destination = "log-analytics",
                LogAnalyticsConfiguration = new ContainerAppLogAnalyticsConfiguration { CustomerId = customerId, SharedKey = sharedKey },
            },
        };
        data.WorkloadProfiles.Add(new ContainerAppWorkloadProfile("Consumption", "Consumption"));
        if (spec.SubnetId is { Length: > 0 } subnet)
        {
            data.VnetConfiguration = new ContainerAppVnetConfiguration { InfrastructureSubnetId = new ResourceIdentifier(subnet) };
        }

        return data;
    }

    private static async Task EnsureEnvironmentStoragesAsync(
        ResourceGroupResource rg,
        ContainerAppManagedEnvironmentResource managedEnv,
        EnvironmentStorageSpec[] storages,
        CancellationToken ct)
    {
        foreach (var storage in storages)
        {
            var account = (await rg.GetStorageAccountAsync(storage.StorageAccount, cancellationToken: ct)).Value;
            var accountKey = (await account.GetKeysAsync(cancellationToken: ct)).Value.Keys[0].Value;
            var properties = new ContainerAppManagedEnvironmentStorageData
            {
                Properties = new ManagedEnvironmentStorageProperties
                {
                    AzureFile = new ContainerAppAzureFileProperties
                    {
                        AccountName = storage.StorageAccount,
                        AccountKey = accountKey,
                        ShareName = storage.ShareName,
                        AccessMode = ContainerAppAccessMode.ReadWrite,
                    },
                },
            };
            _ = await managedEnv.GetContainerAppManagedEnvironmentStorages().CreateOrUpdateAsync(WaitUntil.Completed, storage.Name, properties, ct);
        }
    }

    private static bool IsManagedCollection(string name) => name is "containers" or "env" or "probes" or "volumeMounts" or "volumes" or "secrets" or "registries" or "additionalPortMappings";

    public static ContainerAppTemplate BuildTemplate(ContainerAppSpec spec, string clientId, int targetPort)
    {
        var container = BuildContainer(spec, clientId, targetPort);
        var template = new ContainerAppTemplate
        {
            TerminationGracePeriodSeconds = spec.TerminationGracePeriodSeconds,
            Scale = new ContainerAppScale { MinReplicas = spec.MinReplicas, MaxReplicas = spec.MaxReplicas },
        };
        template.Containers.Add(container);
        foreach (var mount in spec.VolumeMounts)
        {
            template.Volumes.Add(new ContainerAppVolume { Name = mount.Volume, StorageType = ContainerAppStorageType.AzureFile, StorageName = mount.EnvironmentStorage, MountOptions = mount.MountOptions });
        }

        foreach (var file in spec.SecretFiles)
        {
            var volume = new ContainerAppVolume { Name = "secret-" + file.Name, StorageType = ContainerAppStorageType.Secret };
            volume.Secrets.Add(new SecretVolumeItem { SecretRef = file.Name, Path = FileName(file) });
            template.Volumes.Add(volume);
        }

        return template;
    }

    private static ContainerAppContainer BuildContainer(ContainerAppSpec spec, string clientId, int targetPort)
    {
        var container = new ContainerAppContainer { Name = "app", Image = spec.Image, Resources = new AppContainerResources { Cpu = spec.Cpu, Memory = spec.Memory } };
        foreach (var (name, value) in spec.Variables.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            container.Env.Add(new ContainerAppEnvironmentVariable { Name = name, Value = value.Replace(ContainerAppSpec.IdentityClientIdToken, clientId, StringComparison.Ordinal) });
        }

        foreach (var secret in spec.Secrets)
        {
            container.Env.Add(new ContainerAppEnvironmentVariable { Name = secret.Variable, SecretRef = secret.Name });
        }

        foreach (var mount in spec.VolumeMounts)
        {
            container.VolumeMounts.Add(new ContainerAppVolumeMount { VolumeName = mount.Volume, MountPath = mount.MountPath });
        }

        foreach (var file in spec.SecretFiles)
        {
            container.VolumeMounts.Add(new ContainerAppVolumeMount { VolumeName = "secret-" + file.Name, MountPath = file.Path, SubPath = FileName(file) });
        }

        AddContainerProbes(container, spec.ProbePaths, targetPort);
        return container;
    }

    private static void AddContainerProbes(ContainerAppContainer container, string[] probePaths, int targetPort)
    {
        var probeTypes = new[] { ContainerAppProbeType.Liveness, ContainerAppProbeType.Readiness, ContainerAppProbeType.Startup };
        for (var i = 0; i < probePaths.Length && i < probeTypes.Length; i++)
        {
            container.Probes.Add(new ContainerAppProbe { ProbeType = probeTypes[i], HttpGet = new ContainerAppHttpRequestInfo(targetPort) { Path = probePaths[i] }, FailureThreshold = probeTypes[i] == ContainerAppProbeType.Startup ? 30 : 3, PeriodSeconds = 10 });
        }
    }

    private static string FileName(SecretFileSpec file) => file.Path[(file.Path.LastIndexOf('/') + 1)..];
}
