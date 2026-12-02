using Pulumi;
using Pulumi.AzureNative.App;
using Pulumi.AzureNative.App.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Typed factory for Azure Container Apps Managed Environments and attached Azure Files storage mounts.
/// </summary>
public static class ContainerAppsEnvironmentFactory
{
    /// <summary>
    /// Default Consumption workload tier name.
    /// </summary>
    public const string DefaultConsumptionProfileName = "Consumption";

    /// <summary>
    /// Creates a Consumption-backed <see cref="ManagedEnvironment"/> using <see cref="DeploymentNaming"/>.
    /// </summary>
    public static ManagedEnvironment Create(
        DeploymentNaming naming,
        Input<string> resourceGroupName,
        Input<string> logAnalyticsCustomerId,
        Input<string> logAnalyticsSharedKey,
        string consumptionProfileName = DefaultConsumptionProfileName,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null,
        string logicalName = "aca-environment")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(
            logicalName,
            resourceGroupName,
            naming.Location,
            naming.ContainerAppsEnvironmentName,
            logAnalyticsCustomerId,
            logAnalyticsSharedKey,
            consumptionProfileName,
            tags,
            options);
    }

    /// <summary>
    /// Creates a Consumption-backed <see cref="ManagedEnvironment"/> with explicit names and Log Analytics wiring.
    /// </summary>
    public static ManagedEnvironment Create(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> location,
        string environmentName,
        Input<string> logAnalyticsCustomerId,
        Input<string> logAnalyticsSharedKey,
        string consumptionProfileName = DefaultConsumptionProfileName,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        ArgumentNullException.ThrowIfNull(logAnalyticsCustomerId);
        ArgumentNullException.ThrowIfNull(logAnalyticsSharedKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(consumptionProfileName);

        return new ManagedEnvironment(
            logicalName,
            new ManagedEnvironmentArgs
            {
                ResourceGroupName = resourceGroupName,
                Location = location,
                EnvironmentName = environmentName,
                AppLogsConfiguration = new AppLogsConfigurationArgs
                {
                    Destination = "log-analytics",
                    LogAnalyticsConfiguration = new LogAnalyticsConfigurationArgs
                    {
                        CustomerId = logAnalyticsCustomerId,
                        SharedKey = logAnalyticsSharedKey,
                    },
                },
                WorkloadProfiles =
                {
                    new WorkloadProfileArgs
                    {
                        Name = consumptionProfileName,
                        WorkloadProfileType = "Consumption",
                    },
                },
                Tags = ResourceTagHelper.ToInputMap(tags),
            },
            options);
    }

    /// <summary>
    /// Registers an Azure Files share as named storage inside a <see cref="ManagedEnvironment"/>
    /// so stateful Container Apps (such as DevBox) can mount it.
    /// </summary>
    public static ManagedEnvironmentsStorage AttachAzureFilesStorage(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> environmentName,
        string storageName,
        Input<string> storageAccountName,
        Input<string> storageAccountKey,
        string shareName,
        AccessMode? accessMode = null,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(environmentName);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageName);
        ArgumentNullException.ThrowIfNull(storageAccountName);
        ArgumentNullException.ThrowIfNull(storageAccountKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(shareName);

        return new ManagedEnvironmentsStorage(
            logicalName,
            new ManagedEnvironmentsStorageArgs
            {
                ResourceGroupName = resourceGroupName,
                EnvironmentName = environmentName,
                StorageName = storageName,
                Properties = new ManagedEnvironmentStoragePropertiesArgs
                {
                    AzureFile = new AzureFilePropertiesArgs
                    {
                        AccountName = storageAccountName,
                        AccountKey = storageAccountKey,
                        ShareName = shareName,
                        AccessMode = accessMode ?? AccessMode.ReadWrite,
                    },
                },
            },
            options);
    }
}
