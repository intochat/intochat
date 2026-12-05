using Pulumi;
using Pulumi.AzureNative.ContainerRegistry;
using Pulumi.AzureNative.ContainerRegistry.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Typed factory for Azure Container Registries.
/// </summary>
public static class ContainerRegistryFactory
{
    /// <summary>
    /// Creates an Azure Container <see cref="Registry"/> using <see cref="DeploymentNaming.ContainerRegistryName"/>.
    /// </summary>
    public static Registry Create(
        DeploymentNaming naming,
        Input<string> resourceGroupName,
        bool adminUserEnabled = false,
        SkuName? sku = null,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null,
        string logicalName = "container-registry")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(
            logicalName,
            resourceGroupName,
            naming.Location,
            naming.ContainerRegistryName,
            adminUserEnabled,
            sku,
            tags,
            options);
    }

    /// <summary>
    /// Creates an Azure Container <see cref="Registry"/> with an explicit registry name.
    /// </summary>
    public static Registry Create(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> location,
        string registryName,
        bool adminUserEnabled = false,
        SkuName? sku = null,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(registryName);

        return new Registry(
            logicalName,
            new RegistryArgs
            {
                ResourceGroupName = resourceGroupName,
                Location = location,
                RegistryName = registryName,
                AdminUserEnabled = adminUserEnabled,
                Sku = new SkuArgs
                {
                    Name = sku ?? SkuName.Basic,
                },
                Tags = ResourceTagHelper.ToInputMap(tags),
            },
            options);
    }
}
