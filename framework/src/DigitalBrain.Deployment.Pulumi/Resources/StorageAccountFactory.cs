using Pulumi;
using Pulumi.AzureNative.Storage;
using Pulumi.AzureNative.Storage.Inputs;
using FileShare = Pulumi.AzureNative.Storage.FileShare;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Result of provisioning a Storage Account along with its optional Azure Files share and primary key output.
/// </summary>
public sealed record StorageAccountDeployment(
    StorageAccount Account,
    FileShare? WorkspacesShare,
    Output<string> PrimaryKey);

/// <summary>
/// Typed factory for Azure Storage Accounts and Azure Files shares (such as persistent DevBox workspaces).
/// </summary>
public static class StorageAccountFactory
{
    /// <summary>
    /// Default Azure Files share name used for stateful workspace mounts.
    /// </summary>
    public const string DefaultWorkspacesShareName = "workspaces";

    /// <summary>
    /// Creates a <see cref="StorageAccount"/> using <see cref="DeploymentNaming.StorageAccountName"/>
    /// and optionally provisions an Azure Files share for stateful mounts.
    /// </summary>
    public static StorageAccountDeployment Create(
        DeploymentNaming naming,
        Input<string> resourceGroupName,
        string? fileShareName = DefaultWorkspacesShareName,
        int fileShareQuotaGb = 100,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null,
        string logicalName = "storage-account")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(
            logicalName,
            resourceGroupName,
            naming.Location,
            naming.StorageAccountName,
            fileShareName,
            fileShareQuotaGb,
            tags,
            options);
    }

    /// <summary>
    /// Creates a <see cref="StorageAccount"/> with an explicit account name and optional Azure Files share.
    /// </summary>
    public static StorageAccountDeployment Create(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> location,
        string accountName,
        string? fileShareName = DefaultWorkspacesShareName,
        int fileShareQuotaGb = 100,
        IReadOnlyDictionary<string, string>? tags = null,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);

        var account = new StorageAccount(
            logicalName,
            new StorageAccountArgs
            {
                ResourceGroupName = resourceGroupName,
                Location = location,
                AccountName = accountName,
                Kind = Kind.StorageV2,
                Sku = new SkuArgs
                {
                    Name = SkuName.Standard_LRS,
                },
                AllowBlobPublicAccess = false,
                EnableHttpsTrafficOnly = true,
                MinimumTlsVersion = MinimumTlsVersion.TLS1_2,
                Tags = ResourceTagHelper.ToInputMap(tags),
            },
            options);

        FileShare? share = null;
        Output<string> primaryKey;
        if (!string.IsNullOrWhiteSpace(fileShareName))
        {
            share = CreateFileShare(
                $"{logicalName}-{fileShareName.Trim()}",
                resourceGroupName,
                account.Name,
                fileShareName.Trim(),
                fileShareQuotaGb,
                options);
            primaryKey = GetPrimaryAccountKey(resourceGroupName, account.Name);
        }
        else
        {
            primaryKey = Output.CreateSecret(string.Empty);
        }

        return new StorageAccountDeployment(account, share, primaryKey);
    }

    /// <summary>
    /// Creates an Azure Files <see cref="FileShare"/> inside an existing storage account.
    /// </summary>
    public static FileShare CreateFileShare(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> accountName,
        string shareName,
        int shareQuotaGb = 100,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(accountName);
        ArgumentException.ThrowIfNullOrWhiteSpace(shareName);
        ArgumentOutOfRangeException.ThrowIfLessThan(shareQuotaGb, 1);

        return new FileShare(
            logicalName,
            new FileShareArgs
            {
                ResourceGroupName = resourceGroupName,
                AccountName = accountName,
                ShareName = shareName,
                ShareQuota = shareQuotaGb,
                EnabledProtocols = EnabledProtocols.SMB,
            },
            options);
    }

    /// <summary>
    /// Retrieves the primary storage account access key as a Pulumi secret output.
    /// </summary>
    public static Output<string> GetPrimaryAccountKey(
        Input<string> resourceGroupName,
        Input<string> accountName)
    {
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(accountName);

        var keys = ListStorageAccountKeys.Invoke(new ListStorageAccountKeysInvokeArgs
        {
            ResourceGroupName = resourceGroupName,
            AccountName = accountName,
        });

        return Output.CreateSecret(keys.Apply(static result => result.Keys[0].Value));
    }
}
