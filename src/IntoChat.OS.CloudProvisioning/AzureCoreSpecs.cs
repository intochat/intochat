using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.Microsoft.Azure;

public abstract record ResourceSpec
{
    public string Name { get; init; } = "";
    public string ResourceGroup { get; init; } = "";
    public string Location { get; init; } = "";
    public string Env { get; init; } = "";
    public string Owner { get; init; } = "azure";
    public Dictionary<string, string> Tags { get; init; } = [];

    public abstract string Kind { get; }
}

public sealed record ResourceGroupSpec : ResourceSpec
{
    public override string Kind => ResourceKinds.ResourceGroup;
}

public sealed record IdentitySpec : ResourceSpec
{
    public override string Kind => ResourceKinds.Identity;
}

public sealed record LogWorkspaceSpec : ResourceSpec
{
    public int RetentionDays { get; init; } = 30;
    public double DailyQuotaGb { get; init; } = 0.2;

    public override string Kind => ResourceKinds.LogWorkspace;
}

public sealed record StorageAccountSpec : ResourceSpec
{
    public string Sku { get; init; } = "Standard_LRS";

    public override string Kind => ResourceKinds.StorageAccount;
}

public sealed record FileShareSpec : ResourceSpec
{
    public string StorageAccount { get; init; } = "";
    public int QuotaGb { get; init; } = 20;

    public override string Kind => ResourceKinds.FileShare;
}

public sealed record BlobContainerSpec : ResourceSpec
{
    public string StorageAccount { get; init; } = "";

    public override string Kind => ResourceKinds.BlobContainer;
}

public sealed record KeyVaultSpec : ResourceSpec
{
    public string TenantId { get; init; } = "";

    public override string Kind => ResourceKinds.KeyVault;
}

public sealed partial record SecretSpec : ResourceSpec
{
    public string Vault { get; init; } = "";
    public string Value { get; init; } = "";
    public bool Overwrite { get; init; }
    public string Generator { get; init; } = "";
    public bool External { get; init; }

    public static string Reference(string secret) => "{vault-secret:" + secret + "}";

    public static string[] ReferencesIn(string value) =>
        [.. VaultSecretPattern().Matches(value).Select(match => match.Groups[1].Value).Distinct()];

    public static string Substitute(string value, IReadOnlyDictionary<string, string> secrets)
    {
        foreach (var (name, secret) in secrets)
        {
            value = value.Replace(Reference(name), secret, StringComparison.Ordinal);
        }

        return value;
    }

    public override string Kind => ResourceKinds.Secret;

    [GeneratedRegex(@"\{vault-secret:([^}]+)\}")]
    private static partial Regex VaultSecretPattern();
}
