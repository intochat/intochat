using Pulumi;
using Pulumi.AzureNative.Storage;
using Pulumi.AzureNative.Storage.Inputs;
using FileShare = Pulumi.AzureNative.Storage.FileShare;

namespace DigitalBrain.Deployment.Pulumi;

public sealed record StorageAccountDeployment(StorageAccount Account, FileShare? WorkspacesShare, Output<string> PrimaryKey);

public static class StorageAccountFactory
{
    public const string DefaultWorkspacesShareName = "workspaces";

    public static StorageAccountDeployment Create(DeploymentNaming naming, Input<string> resourceGroupName, string? fileShareName = DefaultWorkspacesShareName, int fileShareQuotaGb = 100, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null, string logicalName = "storage-account")
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Create(logicalName, resourceGroupName, naming.Location, naming.StorageAccountName, fileShareName, fileShareQuotaGb, tags, options);
    }

    public static StorageAccountDeployment Create(string logicalName, Input<string> resourceGroupName, Input<string> location, string accountName, string? fileShareName = DefaultWorkspacesShareName, int fileShareQuotaGb = 100, IReadOnlyDictionary<string, string>? tags = null, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);

        var account = new StorageAccount(logicalName, new StorageAccountArgs
        {
            ResourceGroupName = resourceGroupName,
            Location = location,
            AccountName = accountName,
            Kind = Kind.StorageV2,
            Sku = new SkuArgs { Name = SkuName.Standard_LRS },
            AllowBlobPublicAccess = false,
            EnableHttpsTrafficOnly = true,
            MinimumTlsVersion = MinimumTlsVersion.TLS1_2,
            Tags = ResourceTagHelper.ToInputMap(tags),
        }, options);

        if (string.IsNullOrWhiteSpace(fileShareName)) { return new StorageAccountDeployment(account, null, Output.CreateSecret(string.Empty)); }
        var share = CreateFileShare($"{logicalName}-{fileShareName.Trim()}", resourceGroupName, account.Name, fileShareName.Trim(), fileShareQuotaGb, options);
        return new StorageAccountDeployment(account, share, GetPrimaryAccountKey(resourceGroupName, account.Name));
    }

    public static FileShare CreateFileShare(string logicalName, Input<string> resourceGroupName, Input<string> accountName, string shareName, int shareQuotaGb = 100, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(accountName);
        ArgumentException.ThrowIfNullOrWhiteSpace(shareName);
        ArgumentOutOfRangeException.ThrowIfLessThan(shareQuotaGb, 1);

        return new FileShare(logicalName, new FileShareArgs { ResourceGroupName = resourceGroupName, AccountName = accountName, ShareName = shareName, ShareQuota = shareQuotaGb, EnabledProtocols = EnabledProtocols.SMB }, options);
    }

    public static Output<string> GetPrimaryAccountKey(Input<string> resourceGroupName, Input<string> accountName)
    {
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(accountName);
        var keys = ListStorageAccountKeys.Invoke(new ListStorageAccountKeysInvokeArgs { ResourceGroupName = resourceGroupName, AccountName = accountName });
        return Output.CreateSecret(keys.Apply(static result => result.Keys[0].Value));
    }
}
