using Pulumi;
using Pulumi.AzureNative.ManagedIdentity;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Typed factory for Azure User-Assigned Managed Identities.
/// </summary>
public static class ManagedIdentityFactory
{
    /// <summary>
    /// Creates a <see cref="UserAssignedIdentity"/> named via <see cref="DeploymentNaming.ManagedIdentityName"/>.
    /// </summary>
    public static UserAssignedIdentity Create(
        DeploymentNaming naming,
        string role,
        Input<string> resourceGroupName,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(naming);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        var identityName = naming.ManagedIdentityName(role);
        return Create(
            $"identity-{role.Trim()}",
            resourceGroupName,
            naming.Location,
            identityName,
            tags,
            options);
    }

    /// <summary>
    /// Creates a <see cref="UserAssignedIdentity"/> with an explicit resource name.
    /// </summary>
    public static UserAssignedIdentity Create(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> location,
        string identityName,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(identityName);

        return new UserAssignedIdentity(
            logicalName,
            new UserAssignedIdentityArgs
            {
                ResourceGroupName = resourceGroupName,
                Location = location,
                ResourceName = identityName,
                Tags = ResourceTagHelper.ToInputMap(tags),
            },
            options);
    }
}
