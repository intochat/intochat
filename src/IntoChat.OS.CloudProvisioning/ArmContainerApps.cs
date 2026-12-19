using System.ClientModel.Primitives;
using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.ResourceManager;
using Azure.ResourceManager.AppContainers;
using Azure.ResourceManager.AppContainers.Models;
using Azure.ResourceManager.ManagedServiceIdentities;
using Azure.ResourceManager.Models;
using Azure.ResourceManager.Resources;

namespace IntoChat.OS.Modules.Microsoft.Azure;

internal static class ArmContainerApps
{
    private const int ReadyPolls = 120;

    public static Task<ResourceRef> EnsureEnvironment(
        ResourceGroupResource rg,
        ManagedEnvironmentSpec spec,
        AzureLocation location,
        CancellationToken ct)
        => ArmManagedEnvironment.EnsureEnvironment(rg, spec, location, ct);

    public static async Task<ResourceRef> EnsureApp(
        ResourceGroupResource rg,
        ContainerAppSpec spec,
        AzureLocation location,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        var environment = (await rg.GetContainerAppManagedEnvironmentAsync(spec.Environment, ct)).Value;
        var identity = (await rg.GetUserAssignedIdentityAsync(spec.Identity, ct)).Value;
        var existing = await rg.GetContainerApps().GetIfExistsAsync(spec.Name, ct);
        var data = await BuildContainerAppDataAsync(rg, spec, environment, identity, existing.HasValue ? existing.Value : null, location, ct);
        return await ReconcileContainerAppAsync(rg, spec, data, existing.HasValue ? existing.Value : null, timeProvider, ct);
    }

    private static async Task<ContainerAppData> BuildContainerAppDataAsync(
        ResourceGroupResource rg,
        ContainerAppSpec spec,
        ContainerAppManagedEnvironmentResource environment,
        UserAssignedIdentityResource identity,
        ContainerAppResource? existing,
        AzureLocation location,
        CancellationToken ct)
    {
        var identityId = identity.Id.ToString();
        var clientId = identity.Data.ClientId?.ToString() ?? "";
        var targetPort = spec.Ingress.TargetPort > 0 ? spec.Ingress.TargetPort : spec.IngressPort;

        var template = ArmManagedEnvironment.BuildTemplate(spec, clientId, targetPort);
        var configuration = await BuildConfigurationAsync(rg, spec, identityId, targetPort, existing, ct);
        var data = new ContainerAppData(location)
        {
            EnvironmentId = environment.Id,
            WorkloadProfileName = "Consumption",
            Identity = new ManagedServiceIdentity(ManagedServiceIdentityType.UserAssigned),
            Configuration = configuration,
            Template = template,
        };
        data.Identity.UserAssignedIdentities[identity.Id] = new UserAssignedIdentity();
        ArmAzure.ApplyTags(spec, data.Tags);
        return data;
    }

    private static async Task<ContainerAppConfiguration> BuildConfigurationAsync(
        ResourceGroupResource rg,
        ContainerAppSpec spec,
        string identityId,
        int targetPort,
        ContainerAppResource? existing,
        CancellationToken ct)
    {
        var configuration = new ContainerAppConfiguration
        {
            ActiveRevisionsMode = spec.StopBeforeUpdate ? ContainerAppActiveRevisionsMode.Multiple : ContainerAppActiveRevisionsMode.Single,
            Ingress = new ContainerAppIngressConfiguration { External = spec.Ingress.External, TargetPort = targetPort, Transport = ContainerAppIngressTransportMethod.Auto },
        };
        ConfigureIngressDomainsAndPorts(configuration, spec, existing);
        ConfigureSecretsAndRegistries(configuration, spec, identityId);
        await ConfigureExtraRegistriesAsync(rg, configuration, spec, identityId, ct);
        return configuration;
    }

    private static void ConfigureIngressDomainsAndPorts(
        ContainerAppConfiguration configuration,
        ContainerAppSpec spec,
        ContainerAppResource? existing)
    {
        if (spec.StopBeforeUpdate)
        {
            configuration.Ingress.Traffic.Add(new ContainerAppRevisionTrafficWeight { IsLatestRevision = true, Weight = 100 });
        }

        if (existing?.Data.Configuration?.Ingress is { } currentIngress)
        {
            foreach (var domain in currentIngress.CustomDomains)
            {
                configuration.Ingress.CustomDomains.Add(domain);
            }
        }

        foreach (var port in spec.InternalPorts)
        {
            configuration.Ingress.AdditionalPortMappings.Add(new IngressPortMapping(false, port) { ExposedPort = port });
        }
    }

    private static void ConfigureSecretsAndRegistries(ContainerAppConfiguration configuration, ContainerAppSpec spec, string identityId)
    {
        foreach (var secret in spec.Secrets)
        {
            configuration.Secrets.Add(new ContainerAppWritableSecret { Name = secret.Name, KeyVaultUri = new Uri($"https://{secret.Vault}.vault.azure.net/secrets/{secret.VaultSecret}"), Identity = identityId });
        }

        foreach (var file in spec.SecretFiles)
        {
            configuration.Secrets.Add(new ContainerAppWritableSecret { Name = file.Name, KeyVaultUri = new Uri($"https://{file.Vault}.vault.azure.net/secrets/{file.VaultSecret}"), Identity = identityId });
        }

        if (spec.RegistryServer.Length > 0)
        {
            configuration.Registries.Add(new ContainerAppRegistryCredentials { Server = spec.RegistryServer, Identity = identityId });
        }
    }

    private static async Task ConfigureExtraRegistriesAsync(
        ResourceGroupResource rg,
        ContainerAppConfiguration configuration,
        ContainerAppSpec spec,
        string identityId,
        CancellationToken ct)
    {
        foreach (var registry in spec.Registries.Where(entry => entry.Server != spec.RegistryServer))
        {
            if (registry.PasswordSecret.Length > 0)
            {
                var secretName = "registry-" + new string([.. registry.Server.Where(char.IsAsciiLetterOrDigit)]);
                configuration.Secrets.Add(new ContainerAppWritableSecret { Name = secretName, KeyVaultUri = new Uri($"https://{registry.Vault}.vault.azure.net/secrets/{registry.PasswordSecret}"), Identity = identityId });
                configuration.Registries.Add(new ContainerAppRegistryCredentials { Server = registry.Server, Username = registry.Username, PasswordSecretRef = secretName });
            }
            else
            {
                var pullIdentity = registry.Identity.Length > 0 ? (await rg.GetUserAssignedIdentityAsync(registry.Identity, ct)).Value.Id.ToString() : identityId;
                configuration.Registries.Add(new ContainerAppRegistryCredentials { Server = registry.Server, Identity = pullIdentity });
            }
        }
    }

    private static async Task<ResourceRef> ReconcileContainerAppAsync(
        ResourceGroupResource rg,
        ContainerAppSpec spec,
        ContainerAppData data,
        ContainerAppResource? existing,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        using var desiredJson = JsonDocument.Parse(ModelReaderWriter.Write(data, ModelReaderWriterOptions.Json, AzureResourceManagerAppContainersContext.Default).ToString());
        using var existingJson = existing is not null ? JsonDocument.Parse(ModelReaderWriter.Write(existing.Data, ModelReaderWriterOptions.Json, AzureResourceManagerAppContainersContext.Default).ToString()) : null;
        var single = existing is not null && spec.StopBeforeUpdate ? new ArmRevisions(existing) : null;
        if (existingJson is not null && ArmManagedEnvironment.MatchesDesired(desiredJson.RootElement, existingJson.RootElement))
        {
            return await KeepExistingContainerAppAsync(existing!, spec, single, ct);
        }

        Task<ArmOperation<ContainerAppResource>> Update() => rg.GetContainerApps().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, data, ct);
        var made = single is not null && existingJson is not null && !ArmManagedEnvironment.SameTemplate(desiredJson.RootElement, existingJson.RootElement)
            ? await RevisionHandover.StopThenUpdate(single, Update, (Math.Max(spec.TerminationGracePeriodSeconds, 0) + 60) / 5, ReadyPolls, token => Task.Delay(TimeSpan.FromSeconds(5), timeProvider, token), ct)
            : await Update();
        if (single is not null)
        {
            await RevisionHandover.EnsureActive(single, ct);
        }

        return ArmAzure.Ref(made.Value.Id, spec, spec.Name) with { Endpoint = made.Value.Data.Configuration?.Ingress?.Fqdn ?? "" };
    }

    private static async Task<ResourceRef> KeepExistingContainerAppAsync(
        ContainerAppResource existing,
        ContainerAppSpec spec,
        ArmRevisions? single,
        CancellationToken ct)
    {
        if (single is not null)
        {
            await RevisionHandover.EnsureActive(single, ct);
        }

        return ArmAzure.Ref(existing.Id, spec, spec.Name) with { Endpoint = existing.Data.Configuration?.Ingress?.Fqdn ?? "" };
    }
}
