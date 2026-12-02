using Pulumi;
using Pulumi.AzureNative.KeyVault;
using Pulumi.AzureNative.KeyVault.Inputs;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Declaratively manages Azure Key Vault secrets in C#, ensuring every written value is wrapped
/// as a Pulumi secret (<see cref="Output.CreateSecret{T}(T)"/>) and retained on stack deletion.
/// </summary>
public static class KeyVaultSecretManager
{
    /// <summary>
    /// Creates or updates a Key Vault secret from a plaintext string, wrapping its value in
    /// <see cref="Output.CreateSecret{T}(T)"/> and setting <c>RetainOnDelete = true</c>.
    /// </summary>
    public static Secret CreateOrUpdateSecret(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> vaultName,
        string secretName,
        string value,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return CreateOrUpdateSecret(
            logicalName,
            resourceGroupName,
            vaultName,
            secretName,
            Output.CreateSecret(value),
            options);
    }

    /// <summary>
    /// Creates or updates a Key Vault secret from an existing <see cref="Output{T}"/>, wrapping it in
    /// <see cref="Output.CreateSecret{T}(Output{T})"/> and setting <c>RetainOnDelete = true</c>.
    /// </summary>
    public static Secret CreateOrUpdateSecret(
        string logicalName,
        Input<string> resourceGroupName,
        Input<string> vaultName,
        string secretName,
        Output<string> value,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(vaultName);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);
        ArgumentNullException.ThrowIfNull(value);

        var mergedOptions = CustomResourceOptions.Merge(
            options,
            new CustomResourceOptions { RetainOnDelete = true });

        return new Secret(
            logicalName,
            new SecretArgs
            {
                ResourceGroupName = resourceGroupName,
                VaultName = vaultName,
                SecretName = secretName,
                Properties = new SecretPropertiesArgs
                {
                    Value = Output.CreateSecret(value),
                },
            },
            mergedOptions);
    }

    /// <summary>
    /// Creates or updates all non-empty secrets in <paramref name="secrets"/> inside the specified Key Vault.
    /// </summary>
    public static IReadOnlyDictionary<string, Secret> CreateOrUpdateSecrets(
        Input<string> resourceGroupName,
        Input<string> vaultName,
        IReadOnlyDictionary<string, string?> secrets,
        CustomResourceOptions? options = null,
        string logicalNamePrefix = "kv-secret-")
    {
        ArgumentNullException.ThrowIfNull(resourceGroupName);
        ArgumentNullException.ThrowIfNull(vaultName);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalNamePrefix);

        var created = new Dictionary<string, Secret>(StringComparer.Ordinal);
        foreach (var (secretName, secretValue) in secrets)
        {
            if (string.IsNullOrWhiteSpace(secretName) || string.IsNullOrEmpty(secretValue))
            {
                continue;
            }

            created[secretName] = CreateOrUpdateSecret(
                $"{logicalNamePrefix}{secretName}",
                resourceGroupName,
                vaultName,
                secretName,
                secretValue,
                options);
        }

        return created;
    }

    /// <summary>
    /// Builds the versionless Key Vault secret URI (<c>https://{vault}.vault.azure.net/secrets/{name}</c>)
    /// suitable for Azure Container Apps Key Vault secret references.
    /// </summary>
    public static Output<string> BuildSecretUri(Input<string> vaultUri, string secretName)
    {
        ArgumentNullException.ThrowIfNull(vaultUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);

        return vaultUri.Apply(uri => $"{uri.TrimEnd('/')}/secrets/{secretName}");
    }
}
