using System.Globalization;
using System.Security.Cryptography;

namespace IntoChat.OS.Modules.Microsoft.Azure;

public interface IAzureArm
{
    Task<ResourceRef> Ensure(string subscription, ResourceSpec spec, CancellationToken ct);

    Task<string?> ReadSecret(string vault, string name, CancellationToken ct);

    Task<ResourceRef?> Read(string subscription, ResourceRef resource, CancellationToken ct);

    Task Remove(string subscription, ResourceRef resource, CancellationToken ct);

    Task<ResourceRef[]> List(string subscription, string tagValue, CancellationToken ct);

    ValueTask<string> CurrentPrincipalObjectId(CancellationToken ct);

    Task ImportImage(
        string subscription,
        string targetGroup,
        string targetRegistry,
        string sourceRegistryResourceId,
        string sourceImage,
        CancellationToken ct);
}

public sealed record ResourceRef(
    string Id,
    string Kind,
    string Name,
    string ResourceGroup)
{
    public string Endpoint { get; init; } = "";
}

public sealed record FoundationRefs(
    ResourceRef ResourceGroup,
    ResourceRef Identity,
    ResourceRef Environment,
    ResourceRef StorageAccount,
    ResourceRef KeyVault,
    string RegistryServer,
    ResourceRef? Registry = null,
    ResourceRef? Postgres = null);

public sealed class ModuleSettings(IReadOnlyDictionary<string, string> values)
{
    public static ModuleSettings Empty { get; } = new(new Dictionary<string, string>());

    public string? Get(string name) => values.TryGetValue(name, out var value) && value.Length > 0 ? value : null;

    public string Require(string name) => Get(name) ?? throw new InvalidOperationException($"The module setting '{name}' is required.");

    public int? GetInt32(string name) => Get(name) is { } text
        ? int.Parse(text, CultureInfo.InvariantCulture)
        : null;
}

public static class AzureTags
{
    public const string ManagedBy = "managed-by";
    public const string ManagedByValue = "intochat";
    public const string Env = "env";
    public const string Owner = "owner";

    public static Dictionary<string, string> Merge(ResourceSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var tags = new Dictionary<string, string>
        {
            [ManagedBy] = ManagedByValue,
            [Env] = spec.Env,
            [Owner] = spec.Owner,
        };
        foreach (var (name, value) in spec.Tags)
        {
            tags[name] = value;
        }

        return tags;
    }

    public static ResourceSpec Tagged(ResourceSpec spec) => spec with { Tags = Merge(spec) };
}

public static class ResourceKinds
{
    public const string ResourceGroup = "resource-group";
    public const string Identity = "identity";
    public const string LogWorkspace = "log-workspace";
    public const string StorageAccount = "storage-account";
    public const string FileShare = "file-share";
    public const string BlobContainer = "blob-container";
    public const string KeyVault = "key-vault";
    public const string Secret = "secret";
    public const string ManagedEnvironment = "managed-environment";
    public const string ContainerApp = "container-app";
    public const string ContainerAppsJob = "container-apps-job";
    public const string RoleGrant = "role-grant";
    public const string NetworkSecurityGroup = "network-security-group";
    public const string VirtualNetwork = "virtual-network";
    public const string Subnet = "subnet";
    public const string Registry = "registry";
    public const string Postgres = "postgres";
    public const string PostgresDatabase = "postgres-database";
    public const string Foundry = "foundry";
    public const string FoundryDeployment = "foundry-deployment";
    public const string CostGuardrail = "cost-guardrail";
    public const string BudgetKillSwitch = "budget-kill-switch";
}

public static class ResourceNames
{
    public static string For(string prefix, string env, string kind) => $"{prefix}-{env}-{kind}";

    public static string ResourceGroup(string prefix, string env) => $"{prefix}-{env}";

    public static string Identity(string prefix, string env) => For(prefix, env, "id");

    public static string LogWorkspace(string prefix, string env) => For(prefix, env, "log");

    public static string KeyVault(string prefix, string env) => Limit(For(prefix, env, "kv"), 24);

    public static string Postgres(string prefix, string env) => For(prefix, env, "pg");

    public static string Foundry(string prefix, string env) => For(prefix, env, "foundry");

    public static string Registry(string prefix, string env) =>
        Limit(new string([.. $"acr{prefix}{env}".ToLowerInvariant().Where(char.IsAsciiLetterOrDigit)]), 50);

    public static string Environment(string prefix, string env) => For(prefix, env, "env");

    public static string App(string prefix, string env, string app) => For(prefix, env, app);

    public static string StorageAccount(string prefix, string env)
    {
        var name = new string([.. $"{prefix}{env}st".ToLowerInvariant().Where(char.IsAsciiLetterOrDigit)]);
        return Limit(name, 24);
    }

    private static string Limit(string name, int length) => name.Length <= length ? name : name[..length].TrimEnd('-');
}

public static class SecretGenerators
{
    public const string P256Pkcs8 = "p256-pkcs8";
    private const string Base64Prefix = "base64:";

    public static string Base64(int bytes) => Base64Prefix + bytes.ToString(CultureInfo.InvariantCulture);

    public static string Generate(string generator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(generator);
        if (generator == P256Pkcs8)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return Convert.ToBase64String(key.ExportPkcs8PrivateKey());
        }

        if (generator.StartsWith(Base64Prefix, StringComparison.Ordinal)
            && int.TryParse(generator.AsSpan(Base64Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var bytes)
            && bytes is > 0 and <= 1024)
        {
            return Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));
        }

        throw new ArgumentException($"Unknown secret generator '{generator}'.", nameof(generator));
    }

    public static string P256PublicKey(string privateKeyPkcs8Base64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(privateKeyPkcs8Base64);
        using var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKeyPkcs8Base64), out _);
        return Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    }
}
