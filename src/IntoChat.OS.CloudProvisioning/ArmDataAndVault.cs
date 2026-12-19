using System.Net;
using Azure;
using Azure.Core;
using Azure.ResourceManager.ContainerRegistry;
using Azure.ResourceManager.ContainerRegistry.Models;
using Azure.ResourceManager.ManagedServiceIdentities;
using Azure.ResourceManager.Network;
using Azure.ResourceManager.Network.Models;
using Azure.ResourceManager.OperationalInsights;
using Azure.ResourceManager.OperationalInsights.Models;
using Azure.ResourceManager.PostgreSql.FlexibleServers;
using Azure.ResourceManager.PostgreSql.FlexibleServers.Models;
using Azure.ResourceManager.Resources;
using Azure.ResourceManager.Storage;
using Azure.ResourceManager.Storage.Models;
using Azure.Security.KeyVault.Secrets;

namespace IntoChat.OS.Modules.Microsoft.Azure;

internal static class ArmDataAndVault
{
    public static Task<ResourceRef> EnsureIdentity(ResourceGroupResource rg, IdentitySpec spec, AzureLocation location, CancellationToken ct)
    {
        var data = new UserAssignedIdentityData(location);
        ArmAzure.ApplyTags(spec, data.Tags);
        return ArmAzure.EnsureArmResourceAsync(
            spec,
            rg.GetUserAssignedIdentities().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, data, ct),
            static r => r.Id);
    }

    public static Task<ResourceRef> EnsureWorkspace(ResourceGroupResource rg, LogWorkspaceSpec spec, AzureLocation location, CancellationToken ct)
    {
        var data = new OperationalInsightsWorkspaceData(location)
        {
            Sku = new OperationalInsightsWorkspaceSku(OperationalInsightsWorkspaceSkuName.PerGB2018),
            RetentionInDays = spec.RetentionDays,
        };
        ArmAzure.ApplyTags(spec, data.Tags);
        return ArmAzure.EnsureArmResourceAsync(
            spec,
            rg.GetOperationalInsightsWorkspaces().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, data, ct),
            static r => r.Id);
    }

    public static Task<ResourceRef> EnsureStorage(ResourceGroupResource rg, StorageAccountSpec spec, AzureLocation location, CancellationToken ct)
    {
        var content = new StorageAccountCreateOrUpdateContent(new StorageSku(new StorageSkuName(spec.Sku)), StorageKind.StorageV2, location)
        {
            MinimumTlsVersion = StorageMinimumTlsVersion.Tls1_2,
            AllowBlobPublicAccess = false,
        };
        ArmAzure.ApplyTags(spec, content.Tags);
        return ArmAzure.EnsureArmResourceAsync(
            spec,
            rg.GetStorageAccounts().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, content, ct),
            static r => r.Id);
    }

    public static async Task<ResourceRef> EnsureShare(ResourceGroupResource rg, FileShareSpec spec, CancellationToken ct)
    {
        var account = (await rg.GetStorageAccountAsync(spec.StorageAccount, cancellationToken: ct)).Value;
        return await ArmAzure.EnsureArmResourceAsync(
            spec,
            account.GetFileService().GetFileShares().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, new FileShareData { ShareQuota = spec.QuotaGb }, cancellationToken: ct),
            static r => r.Id);
    }

    public static async Task<ResourceRef> EnsureContainer(ResourceGroupResource rg, BlobContainerSpec spec, CancellationToken ct)
    {
        var account = (await rg.GetStorageAccountAsync(spec.StorageAccount, cancellationToken: ct)).Value;
        return await ArmAzure.EnsureArmResourceAsync(
            spec,
            account.GetBlobService().GetBlobContainers().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, new BlobContainerData { PublicAccess = StoragePublicAccessType.None }, ct),
            static r => r.Id);
    }

    public static Task<ResourceRef> EnsureRegistry(ResourceGroupResource rg, RegistrySpec spec, AzureLocation location, CancellationToken ct)
    {
        var data = new ContainerRegistryData(location, new ContainerRegistrySku(new ContainerRegistrySkuName(spec.Sku)))
        {
            IsAdminUserEnabled = false,
        };
        ArmAzure.ApplyTags(spec, data.Tags);
        return ArmAzure.EnsureArmResourceAsync(
            spec,
            rg.GetContainerRegistries().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, data, ct),
            static r => r.Id,
            static r => r.Data.LoginServer ?? "");
    }

    public static async Task ImportImageAsync(
        SubscriptionResource sub,
        string targetGroup,
        string targetRegistry,
        string sourceRegistryResourceId,
        string sourceImage,
        CancellationToken ct)
    {
        var rg = (await sub.GetResourceGroupAsync(targetGroup, ct)).Value;
        var registry = (await rg.GetContainerRegistryAsync(targetRegistry, ct)).Value;
        var slash = sourceImage.IndexOf('/');
        var imageRef = slash > 0 && sourceImage[..slash].Contains('.', StringComparison.Ordinal)
            ? sourceImage[(slash + 1)..]
            : sourceImage;
        var source = new ContainerRegistryImportSource(imageRef) { ResourceId = new ResourceIdentifier(sourceRegistryResourceId) };
        var content = new ContainerRegistryImportImageContent(source) { Mode = ContainerRegistryImportMode.Force };
        var repoEnd = imageRef.IndexOfAny(['@', ':']);
        var repoName = repoEnd > 0 ? imageRef[..repoEnd] : imageRef;
        content.TargetTags.Add($"{repoName}:latest");
        _ = await registry.ImportImageAsync(WaitUntil.Completed, content, ct);
    }

    public static async Task<ResourceRef> EnsurePostgres(
        ResourceGroupResource rg,
        PostgresSpec spec,
        SecretClient secrets,
        AzureLocation location,
        CancellationToken ct)
    {
        var server = await EnsurePostgresServerAsync(rg.GetPostgreSqlFlexibleServers(), spec, secrets, location, ct);
        await EnsureAllowAzureFirewallRuleAsync(server, ct);
        return ArmAzure.Ref(server.Id, spec, spec.Name) with { Endpoint = server.Data.FullyQualifiedDomainName ?? "" };
    }

    public static async Task<ResourceRef> EnsurePostgresDatabase(ResourceGroupResource rg, PostgresDatabaseSpec spec, CancellationToken ct)
    {
        var server = (await rg.GetPostgreSqlFlexibleServerAsync(spec.Server, ct)).Value;
        var databases = server.GetPostgreSqlFlexibleServerDatabases();
        var existing = await FindResourceAsync(() => databases.GetAsync(spec.Name, ct));
        return existing is not null
            ? ArmAzure.Ref(existing.Id, spec, spec.Name)
            : await ArmAzure.EnsureArmResourceAsync(
                spec,
                databases.CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, new PostgreSqlFlexibleServerDatabaseData(), ct),
                static r => r.Id);
    }

    public static Task<ResourceRef> EnsureNetworkSecurityGroup(ResourceGroupResource rg, NetworkSecurityGroupSpec spec, AzureLocation location, CancellationToken ct)
    {
        var data = new NetworkSecurityGroupData { Location = location };
        foreach (var rule in spec.Rules)
        {
            data.SecurityRules.Add(new SecurityRuleData
            {
                Name = rule.Name,
                Priority = rule.Priority,
                Direction = new SecurityRuleDirection(rule.Direction),
                Access = new SecurityRuleAccess(rule.Access),
                Protocol = new SecurityRuleProtocol(rule.Protocol),
                SourceAddressPrefix = "*",
                SourcePortRange = "*",
                DestinationAddressPrefix = rule.DestinationAddressPrefix,
                DestinationPortRange = rule.DestinationPortRange,
            });
        }

        ArmAzure.ApplyTags(spec, data.Tags);
        return ArmAzure.EnsureArmResourceAsync(
            spec,
            rg.GetNetworkSecurityGroups().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, data, ct),
            static r => r.Id);
    }

    public static Task<ResourceRef> EnsureVirtualNetwork(ResourceGroupResource rg, VirtualNetworkSpec spec, AzureLocation location, CancellationToken ct)
    {
        var data = new VirtualNetworkData { Location = location };
        data.AddressPrefixes.Add(spec.AddressSpace);
        ArmAzure.ApplyTags(spec, data.Tags);
        return ArmAzure.EnsureArmResourceAsync(
            spec,
            rg.GetVirtualNetworks().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, data, ct),
            static r => r.Id);
    }

    public static async Task<ResourceRef> EnsureSubnet(ResourceGroupResource rg, SubnetSpec spec, CancellationToken ct)
    {
        var network = (await rg.GetVirtualNetworkAsync(spec.VirtualNetwork, cancellationToken: ct)).Value;
        var data = new SubnetData { Name = spec.Name, AddressPrefix = spec.AddressPrefix };
        if (spec.NetworkSecurityGroup.Length > 0)
        {
            var group = (await rg.GetNetworkSecurityGroupAsync(spec.NetworkSecurityGroup, cancellationToken: ct)).Value;
            data.NetworkSecurityGroup = new NetworkSecurityGroupData { Id = group.Id };
        }

        if (spec.DelegationService.Length > 0)
        {
            data.Delegations.Add(new ServiceDelegation { Name = spec.Name, ServiceName = spec.DelegationService });
        }

        return await ArmAzure.EnsureArmResourceAsync(
            spec,
            network.GetSubnets().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, data, ct),
            static r => r.Id);
    }

    private static async Task<PostgreSqlFlexibleServerResource> EnsurePostgresServerAsync(
        PostgreSqlFlexibleServerCollection servers,
        PostgresSpec spec,
        SecretClient secrets,
        AzureLocation location,
        CancellationToken ct)
    {
        var existing = await FindResourceAsync(() => servers.GetAsync(spec.Name, ct));
        if (existing is not null
            && existing.Data.State == PostgreSqlFlexibleServerState.Ready
            && string.Equals(existing.Data.Sku?.Name, spec.Sku, StringComparison.OrdinalIgnoreCase)
            && existing.Data.StorageSizeInGB == spec.StorageGb)
        {
            return existing;
        }

        var password = (await secrets.GetSecretAsync(spec.AdminPasswordSecret, cancellationToken: ct)).Value.Value
            ?? throw new InvalidOperationException($"Secret {spec.AdminPasswordSecret} has no value for the Postgres admin password.");
        var data = new PostgreSqlFlexibleServerData(location)
        {
            Sku = new PostgreSqlFlexibleServerSku(spec.Sku, new PostgreSqlFlexibleServerSkuTier(spec.Tier)),
            Version = new PostgreSqlFlexibleServerVersion(spec.Version),
            AdministratorLogin = spec.AdminLogin,
            AdministratorLoginPassword = password,
            StorageSizeInGB = spec.StorageGb,
        };
        ArmAzure.ApplyTags(spec, data.Tags);
        return (await servers.CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, data, ct)).Value;
    }

    private static async Task EnsureAllowAzureFirewallRuleAsync(PostgreSqlFlexibleServerResource server, CancellationToken ct)
    {
        const string firewallRuleName = "AllowAllAzureServicesAndResourcesWithinAzureIps";
        var firewallRules = server.GetPostgreSqlFlexibleServerFirewallRules();
        if (!(await firewallRules.ExistsAsync(firewallRuleName, ct)).Value)
        {
            _ = await firewallRules.CreateOrUpdateAsync(WaitUntil.Completed, firewallRuleName, new PostgreSqlFlexibleServerFirewallRuleData(IPAddress.Any, IPAddress.Any), ct);
        }
    }

    private static async Task<T?> FindResourceAsync<T>(Func<Task<Response<T>>> fetch) where T : class
    {
        try { return (await fetch()).Value; }
        catch (RequestFailedException ex) when (ex.Status == 404) { return null; }
    }
}
