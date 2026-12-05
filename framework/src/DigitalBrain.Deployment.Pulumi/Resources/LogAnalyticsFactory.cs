using Pulumi;
using Pulumi.AzureNative.OperationalInsights;
using Pulumi.AzureNative.OperationalInsights.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Typed factory for Azure Log Analytics Workspaces and shared key retrieval.
/// </summary>
public static class LogAnalyticsFactory
{
    /// <summary>
    /// Creates a Log Analytics <see cref="Workspace"/> using <see cref="DeploymentNaming.LogAnalyticsName"/>.
    /// </summary>
    public static Workspace Create(
        DeploymentNaming naming,
        Input<string> resourceGroupName,
        int retentionInDays = 30,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null,
        string logicalName = "log-analytics")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(
            logicalName,
            resourceGroupName,
            naming.Location,
            naming.LogAnalyticsName,
            retentionInDays,
            tags,
            options);
    }

    /// <summary>
    /// Creates a Log Analytics <see cref="Workspace"/> with an explicit workspace name.
    /// </summary>
    public static Workspace Create(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> location,
        string workspaceName,
        int retentionInDays = 30,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceName);
        ArgumentOutOfRangeException.ThrowIfLessThan(retentionInDays, 30);

        return new Workspace(
            logicalName,
            new WorkspaceArgs
            {
                ResourceGroupName = resourceGroupName,
                Location = location,
                WorkspaceName = workspaceName,
                RetentionInDays = retentionInDays,
                Sku = new WorkspaceSkuArgs
                {
                    Name = WorkspaceSkuNameEnum.PerGB2018,
                },
                Tags = ResourceTagHelper.ToInputMap(tags),
            },
            options);
    }

    /// <summary>
    /// Retrieves the primary shared key for a Log Analytics workspace as a Pulumi secret output.
    /// </summary>
    public static Output<string> GetPrimarySharedKey(
        Input<string> resourceGroupName,
        Input<string> workspaceName)
    {
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(workspaceName);

        var sharedKeys = GetSharedKeys.Invoke(new GetSharedKeysInvokeArgs
        {
            ResourceGroupName = resourceGroupName,
            WorkspaceName = workspaceName,
        });

        return Output.CreateSecret(sharedKeys.Apply(static result => result.PrimarySharedKey ?? string.Empty));
    }
}
