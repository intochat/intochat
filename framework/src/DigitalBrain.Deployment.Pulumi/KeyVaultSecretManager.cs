using Pulumi;
using Pulumi.AzureNative.KeyVault;
using Pulumi.AzureNative.KeyVault.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

public static class KeyVaultSecretManager
{
    public static Secret CreateOrUpdateSecret(string logicalName, Input<string> resourceGroupName, Input<string> vaultName, string secretName, string value, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return CreateOrUpdateSecret(logicalName, resourceGroupName, vaultName, secretName, Output.CreateSecret(value), options);
    }

    public static Secret CreateOrUpdateSecret(string logicalName, Input<string> resourceGroupName, Input<string> vaultName, string secretName, Output<string> value, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(vaultName);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);
        ArgumentNullException.ThrowIfNull(value);

        var mergedOptions = CustomResourceOptions.Merge(options, new CustomResourceOptions { RetainOnDelete = true });
        return new Secret(logicalName, new SecretArgs
        {
            ResourceGroupName = resourceGroupName,
            VaultName = vaultName,
            SecretName = secretName,
            Properties = new SecretPropertiesArgs { Value = Output.CreateSecret(value) },
        }, mergedOptions);
    }

    public static IReadOnlyDictionary<string, Secret> CreateOrUpdateSecrets(Input<string> resourceGroupName, Input<string> vaultName, IReadOnlyDictionary<string, string?> secrets, CustomResourceOptions? options = null, string logicalNamePrefix = "kv-secret-")
    {
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(vaultName);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalNamePrefix);

        var created = new Dictionary<string, Secret>(StringComparer.Ordinal);
        foreach (var (secretName, secretValue) in secrets)
        {
            if (string.IsNullOrWhiteSpace(secretName) || string.IsNullOrEmpty(secretValue)) { continue; }
            created[secretName] = CreateOrUpdateSecret($"{logicalNamePrefix}{secretName}", resourceGroupName, vaultName, secretName, secretValue, options);
        }
        return created;
    }

    public static Output<string> BuildSecretUri(Input<string> vaultUri, string secretName)
    {
        ArgumentNullException.ThrowIfNull(vaultUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);
        return vaultUri.Apply(uri => $"{uri.TrimEnd('/')}/secrets/{secretName}");
    }
}
