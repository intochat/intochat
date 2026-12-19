using Azure;
using Azure.Core;
using Azure.ResourceManager.KeyVault;
using Azure.ResourceManager.KeyVault.Models;
using Azure.ResourceManager.Resources;
using Azure.Security.KeyVault.Secrets;
using AzureSdk = Azure;

namespace IntoChat.OS.Modules.Microsoft.Azure;

internal static class ArmVaultSecrets
{
    public static async Task<ResourceRef> EnsureVault(
        SubscriptionResource sub,
        ResourceGroupResource rg,
        KeyVaultSpec spec,
        AzureLocation location,
        CancellationToken ct)
    {
        var tenant = Guid.TryParse(spec.TenantId, out var given)
            ? given
            : (await sub.GetAsync(ct)).Value.Data.TenantId ?? throw new InvalidOperationException("The subscription has no tenant id.");
        var properties = new AzureSdk.ResourceManager.KeyVault.Models.KeyVaultProperties(tenant, new KeyVaultSku(KeyVaultSkuFamily.A, KeyVaultSkuName.Standard))
        {
            EnableRbacAuthorization = true,
        };
        var content = new KeyVaultCreateOrUpdateContent(location, properties);
        ArmAzure.ApplyTags(spec, content.Tags);
        return await ArmAzure.EnsureArmResourceAsync(
            spec,
            rg.GetKeyVaults().CreateOrUpdateAsync(WaitUntil.Completed, spec.Name, content, ct),
            static r => r.Id);
    }

    public static async Task<KeyVaultSecret?> FindSecret(SecretClient client, string name, CancellationToken ct)
    {
        try
        {
            return (await client.GetSecretAsync(name, cancellationToken: ct)).Value;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public static async Task<ResourceRef> EnsureSecret(SecretClient client, SecretSpec spec, CancellationToken ct)
    {
        var existing = await FindSecret(client, spec.Name, ct);
        if (spec.External)
        {
            return existing is { Value.Length: > 0 }
                ? SecretRef(spec, existing)
                : throw new InvalidOperationException(
                    $"The external secret '{spec.Name}' is not set in vault '{spec.Vault}'. Set it once with: az keyvault secret set --vault-name {spec.Vault} --name {spec.Name} --value <value>");
        }

        if (spec.Generator.Length > 0)
        {
            return existing is not null
                ? SecretRef(spec, existing)
                : SecretRef(spec, (await client.SetSecretAsync(spec.Name, SecretGenerators.Generate(spec.Generator), ct)).Value);
        }

        return await WriteOrKeepSecretAsync(client, spec, existing, ct);
    }

    private static async Task<ResourceRef> WriteOrKeepSecretAsync(
        SecretClient client,
        SecretSpec spec,
        KeyVaultSecret? existing,
        CancellationToken ct)
    {
        if (!spec.Overwrite && existing is not null)
        {
            return SecretRef(spec, existing);
        }

        var referenced = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in SecretSpec.ReferencesIn(spec.Value))
        {
            referenced[name] = (await client.GetSecretAsync(name, cancellationToken: ct)).Value.Value;
        }

        var value = SecretSpec.Substitute(spec.Value, referenced);
        if (existing is not null && string.Equals(existing.Value, value, StringComparison.Ordinal))
        {
            return SecretRef(spec, existing);
        }

        var made = await client.SetSecretAsync(spec.Name, value, ct);
        return SecretRef(spec, made.Value);
    }

    private static ResourceRef SecretRef(SecretSpec spec, KeyVaultSecret secret) =>
        new(secret.Id.ToString(), spec.Kind, spec.Name, spec.ResourceGroup);
}
