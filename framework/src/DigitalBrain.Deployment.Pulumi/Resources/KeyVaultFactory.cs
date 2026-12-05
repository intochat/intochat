using Pulumi;
using Pulumi.AzureNative.Authorization;
using Pulumi.AzureNative.KeyVault;
using Pulumi.AzureNative.KeyVault.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Typed factory for RBAC-authorized Azure Key Vaults.
/// </summary>
public static class KeyVaultFactory
{
    /// <summary>
    /// Resolves the active Azure AD tenant ID from the current Pulumi client configuration.
    /// </summary>
    public static Output<string> GetCurrentTenantId()
        => GetClientConfig.Invoke().Apply(static config => config.TenantId);

    /// <summary>
    /// Creates an Azure Key <see cref="Vault"/> using <see cref="DeploymentNaming.KeyVaultName"/>.
    /// </summary>
    public static Vault Create(
        DeploymentNaming naming,
        Input<string> resourceGroupName,
        Input<string>? tenantId = null,
        bool enableRbacAuthorization = true,
        bool enableSoftDelete = true,
        int softDeleteRetentionInDays = 90,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null,
        string logicalName = "key-vault")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(
            logicalName,
            resourceGroupName,
            naming.Location,
            naming.KeyVaultName,
            tenantId ?? GetCurrentTenantId(),
            enableRbacAuthorization,
            enableSoftDelete,
            softDeleteRetentionInDays,
            tags,
            options);
    }

    /// <summary>
    /// Creates an Azure Key <see cref="Vault"/> with an explicit vault name and tenant ID.
    /// </summary>
    public static Vault Create(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> location,
        string vaultName,
        Input<string> tenantId,
        bool enableRbacAuthorization = true,
        bool enableSoftDelete = true,
        int softDeleteRetentionInDays = 90,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultName);
        ArgumentNullException.ThrowIfNull(tenantId);
        ArgumentOutOfRangeException.ThrowIfLessThan(softDeleteRetentionInDays, 7);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(softDeleteRetentionInDays, 90);

        return new Vault(
            logicalName,
            new VaultArgs
            {
                ResourceGroupName = resourceGroupName,
                Location = location,
                VaultName = vaultName,
                Properties = new VaultPropertiesArgs
                {
                    TenantId = tenantId,
                    Sku = new SkuArgs
                    {
                        Family = SkuFamily.A,
                        Name = SkuName.Standard,
                    },
                    EnableRbacAuthorization = enableRbacAuthorization,
                    EnableSoftDelete = enableSoftDelete,
                    SoftDeleteRetentionInDays = softDeleteRetentionInDays,
                },
                Tags = ResourceTagHelper.ToInputMap(tags),
            },
            options);
    }
}
