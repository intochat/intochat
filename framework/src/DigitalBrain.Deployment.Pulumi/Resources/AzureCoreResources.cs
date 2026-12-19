using Pulumi;
using Pulumi.AzureNative.Authorization;
using Pulumi.AzureNative.ContainerRegistry;
using Pulumi.AzureNative.KeyVault;
using Pulumi.AzureNative.KeyVault.Inputs;
using Pulumi.AzureNative.ManagedIdentity;
using Pulumi.AzureNative.OperationalInsights;
using Pulumi.AzureNative.OperationalInsights.Inputs;
using Pulumi.AzureNative.Resources;
using AcrSkuArgs = Pulumi.AzureNative.ContainerRegistry.Inputs.SkuArgs;
using AcrSkuName = Pulumi.AzureNative.ContainerRegistry.SkuName;
using KvSkuArgs = Pulumi.AzureNative.KeyVault.Inputs.SkuArgs;
using KvSkuFamily = Pulumi.AzureNative.KeyVault.SkuFamily;
using KvSkuName = Pulumi.AzureNative.KeyVault.SkuName;

namespace DigitalBrain.Deployment.Pulumi;

internal static class ResourceTagHelper
{
    public static InputMap<string> ToInputMap(IReadOnlyDictionary<string, string>? tags)
    {
        var map = new InputMap<string>();
        if (tags is null) { return map; }
        foreach (var (key, value) in tags)
        {
            if (!string.IsNullOrWhiteSpace(key) && value is not null) { map.Add(key, value); }
        }
        return map;
    }
}

public static class ResourceGroupFactory
{
    public static ResourceGroup Create(DeploymentNaming naming, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null, string logicalName = "resource-group")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(logicalName, naming.ResourceGroupName, naming.Location, tags, options);
    }

    public static ResourceGroup Create(string logicalName, string resourceGroupName, string location, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceGroupName);
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        return new ResourceGroup(logicalName, new ResourceGroupArgs { ResourceGroupName = resourceGroupName, Location = location, Tags = ResourceTagHelper.ToInputMap(tags) }, options);
    }
}

public static class ManagedIdentityFactory
{
    public static UserAssignedIdentity Create(DeploymentNaming naming, string role, Input<string> resourceGroupName, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(naming);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        return Create($"identity-{role.Trim()}", resourceGroupName, naming.Location, naming.ManagedIdentityName(role), tags, options);
    }

    public static UserAssignedIdentity Create(string logicalName, Input<string> resourceGroupName, Input<string> location, string identityName, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(identityName);
        return new UserAssignedIdentity(logicalName, new UserAssignedIdentityArgs { ResourceGroupName = resourceGroupName, Location = location, ResourceName = identityName, Tags = ResourceTagHelper.ToInputMap(tags) }, options);
    }
}

public static class ContainerRegistryFactory
{
    public static Registry Create(DeploymentNaming naming, Input<string> resourceGroupName, bool adminUserEnabled = false, AcrSkuName? sku = null, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null, string logicalName = "container-registry")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(logicalName, resourceGroupName, naming.Location, naming.ContainerRegistryName, adminUserEnabled, sku, tags, options);
    }

    public static Registry Create(string logicalName, Input<string> resourceGroupName, Input<string> location, string registryName, bool adminUserEnabled = false, AcrSkuName? sku = null, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(registryName);
        return new Registry(logicalName, new RegistryArgs { ResourceGroupName = resourceGroupName, Location = location, RegistryName = registryName, AdminUserEnabled = adminUserEnabled, Sku = new AcrSkuArgs { Name = sku ?? AcrSkuName.Basic }, Tags = ResourceTagHelper.ToInputMap(tags) }, options);
    }
}

public static class LogAnalyticsFactory
{
    public static Workspace Create(DeploymentNaming naming, Input<string> resourceGroupName, int retentionInDays = 30, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null, string logicalName = "log-analytics")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(logicalName, resourceGroupName, naming.Location, naming.LogAnalyticsName, retentionInDays, tags, options);
    }

    public static Workspace Create(string logicalName, Input<string> resourceGroupName, Input<string> location, string workspaceName, int retentionInDays = 30, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceName);
        ArgumentOutOfRangeException.ThrowIfLessThan(retentionInDays, 30);
        return new Workspace(logicalName, new WorkspaceArgs { ResourceGroupName = resourceGroupName, Location = location, WorkspaceName = workspaceName, RetentionInDays = retentionInDays, Sku = new WorkspaceSkuArgs { Name = WorkspaceSkuNameEnum.PerGB2018 }, Tags = ResourceTagHelper.ToInputMap(tags) }, options);
    }

    public static Output<string> GetPrimarySharedKey(Input<string> resourceGroupName, Input<string> workspaceName)
    {
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(workspaceName);
        var sharedKeys = GetSharedKeys.Invoke(new GetSharedKeysInvokeArgs { ResourceGroupName = resourceGroupName, WorkspaceName = workspaceName });
        return Output.CreateSecret(sharedKeys.Apply(static result => result.PrimarySharedKey ?? string.Empty));
    }
}

public static class KeyVaultFactory
{
    public static Output<string> GetCurrentTenantId()
        => GetClientConfig.Invoke().Apply(static config => config.TenantId);

    public static Vault Create(DeploymentNaming naming, Input<string> resourceGroupName, Input<string>? tenantId = null, bool enableRbacAuthorization = true, bool enableSoftDelete = true, int softDeleteRetentionInDays = 90, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null, string logicalName = "key-vault")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(logicalName, resourceGroupName, naming.Location, naming.KeyVaultName, tenantId ?? GetCurrentTenantId(), enableRbacAuthorization, enableSoftDelete, softDeleteRetentionInDays, tags, options);
    }

    public static Vault Create(string logicalName, Input<string> resourceGroupName, Input<string> location, string vaultName, Input<string> tenantId, bool enableRbacAuthorization = true, bool enableSoftDelete = true, int softDeleteRetentionInDays = 90, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultName);
        ArgumentNullException.ThrowIfNull(tenantId);
        ArgumentOutOfRangeException.ThrowIfLessThan(softDeleteRetentionInDays, 7);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(softDeleteRetentionInDays, 90);
        return new Vault(logicalName, new VaultArgs
        {
            ResourceGroupName = resourceGroupName,
            Location = location,
            VaultName = vaultName,
            Properties = new VaultPropertiesArgs { TenantId = tenantId, Sku = new KvSkuArgs { Family = KvSkuFamily.A, Name = KvSkuName.Standard }, EnableRbacAuthorization = enableRbacAuthorization, EnableSoftDelete = enableSoftDelete, SoftDeleteRetentionInDays = softDeleteRetentionInDays },
            Tags = ResourceTagHelper.ToInputMap(tags),
        }, options);
    }
}
