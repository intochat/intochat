using Pulumi;
using Pulumi.AzureNative.Resources;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Typed factory for Azure Resource Groups.
/// </summary>
public static class ResourceGroupFactory
{
    /// <summary>
    /// Creates an Azure <see cref="ResourceGroup"/> using <see cref="DeploymentNaming"/>.
    /// </summary>
    public static ResourceGroup Create(
        DeploymentNaming naming,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null,
        string logicalName = "resource-group")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(logicalName, naming.ResourceGroupName, naming.Location, tags, options);
    }

    /// <summary>
    /// Creates an Azure <see cref="ResourceGroup"/> with an explicit name and location.
    /// </summary>
    public static ResourceGroup Create(
        string logicalName,
        string resourceGroupName,
        string location,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceGroupName);
        ArgumentException.ThrowIfNullOrWhiteSpace(location);

        return new ResourceGroup(
            logicalName,
            new ResourceGroupArgs
            {
                ResourceGroupName = resourceGroupName,
                Location = location,
                Tags = ResourceTagHelper.ToInputMap(tags),
            },
            options);
    }
}
