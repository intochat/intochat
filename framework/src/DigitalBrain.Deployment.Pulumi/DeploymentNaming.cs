using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Derives deterministic, Azure-compliant resource names for a deployment prefix, environment,
/// location, and subscription ID without hardcoded environment or subscription exclusions.
/// </summary>
public sealed partial class DeploymentNaming
{
    private const string Base36Alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
    private const ulong Base36SixCharModulus = 2_176_782_336UL; // 36^6
    private const int KeyVaultMaxLength = 24;
    private const int StorageAccountMaxLength = 24;
    private const int ContainerRegistryMaxLength = 50;
    private const int AiFoundryMaxLength = 32;
    private const int ContainerAppMaxLength = 32;
    private const int PolicyNameMaxLength = 64;

    /// <summary>
    /// Initializes a new <see cref="DeploymentNaming"/> instance and validates all naming inputs.
    /// </summary>
    public DeploymentNaming(string prefix, string environment, string location, string subscriptionId)
    {
        Prefix = ValidateSlug(prefix, nameof(prefix));
        Environment = ValidateSlug(environment, nameof(environment));
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        Location = location.Trim();

        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        if (!Guid.TryParse(subscriptionId.Trim(), out var parsedSubscriptionId))
        {
            throw new ArgumentException("SubscriptionId must be a valid GUID.", nameof(subscriptionId));
        }

        SubscriptionId = parsedSubscriptionId.ToString("D", CultureInfo.InvariantCulture);
        Stem = $"{Prefix}-{Environment}";
        ResourceGroupName = $"{Stem}-rg";
        ContainerAppsEnvironmentName = $"{Stem}-aca-env";
        LogAnalyticsName = $"{Stem}-logs";
        SubscriptionScopeHash = ComputeBase36Hash($"{SubscriptionId.ToLowerInvariant()}:{ResourceGroupName}");
        KeyVaultName = BuildKeyVaultName(Stem, SubscriptionScopeHash);
        StorageAccountName = BuildStorageAccountName(Stem, SubscriptionScopeHash);
        ContainerRegistryName = BuildContainerRegistryName(Stem, SubscriptionScopeHash);
        AiFoundryAccountName = BuildAiFoundryAccountName(Stem, SubscriptionScopeHash);
    }

    /// <summary>Normalized deployment prefix (<c>[a-z0-9-]</c>).</summary>
    public string Prefix { get; }

    /// <summary>Normalized environment name (<c>[a-z0-9-]</c>).</summary>
    public string Environment { get; }

    /// <summary>Azure region name.</summary>
    public string Location { get; }

    /// <summary>Canonical lowercase Azure subscription GUID.</summary>
    public string SubscriptionId { get; }

    /// <summary>Base naming stem (<c>{prefix}-{environment}</c>).</summary>
    public string Stem { get; }

    /// <summary>Deterministic 6-character lowercase base36 SHA-256 hash of <c>{subscriptionId}:{resourceGroupName}</c>.</summary>
    public string SubscriptionScopeHash { get; }

    /// <summary>Azure Resource Group name (<c>{stem}-rg</c>).</summary>
    public string ResourceGroupName { get; }

    /// <summary>Azure Container Apps Managed Environment name (<c>{stem}-aca-env</c>).</summary>
    public string ContainerAppsEnvironmentName { get; }

    /// <summary>Azure Log Analytics workspace name (<c>{stem}-logs</c>).</summary>
    public string LogAnalyticsName { get; }

    /// <summary>Globally unique Azure Key Vault name (3..24 chars, starts with an ASCII letter).</summary>
    public string KeyVaultName { get; }

    /// <summary>Globally unique Azure Storage Account name (3..24 lowercase alphanumeric chars).</summary>
    public string StorageAccountName { get; }

    /// <summary>Globally unique Azure Container Registry name (5..50 alphanumeric chars).</summary>
    public string ContainerRegistryName { get; }

    /// <summary>Globally unique Azure AI Foundry / Cognitive Services account &amp; custom subdomain name (3..32 lowercase alphanumeric/hyphen chars).</summary>
    public string AiFoundryAccountName { get; }

    /// <summary>Azure resource scope string for the deployment resource group.</summary>
    public string ResourceGroupScope => $"/subscriptions/{SubscriptionId}/resourceGroups/{ResourceGroupName}";

    /// <summary>Azure resource scope string for the deployment subscription.</summary>
    public string SubscriptionScope => $"/subscriptions/{SubscriptionId}";

    /// <summary>Derives a User-Assigned Managed Identity name for the given role.</summary>
    public string ManagedIdentityName(string role)
    {
        var normalizedRole = ValidateSlug(role, nameof(role));
        return $"{Stem}-{normalizedRole}-id";
    }

    /// <summary>Derives an Azure Container App name for the given role (clamped to 32 chars if needed).</summary>
    public string ContainerAppName(string role)
    {
        var normalizedRole = ValidateSlug(role, nameof(role));
        var candidate = $"{Stem}-{normalizedRole}";
        if (candidate.Length <= ContainerAppMaxLength)
        {
            return candidate;
        }

        var maxStemLen = ContainerAppMaxLength - normalizedRole.Length - 1;
        if (maxStemLen <= 0)
        {
            return candidate[..ContainerAppMaxLength].TrimEnd('-');
        }

        var truncatedStem = Stem[..maxStemLen].TrimEnd('-');
        if (string.IsNullOrEmpty(truncatedStem))
        {
            return normalizedRole.Length <= ContainerAppMaxLength
                ? normalizedRole
                : normalizedRole[..ContainerAppMaxLength].TrimEnd('-');
        }

        return $"{truncatedStem}-{normalizedRole}";
    }

    /// <summary>Derives an Azure Policy resource name clamped to 64 characters.</summary>
    public string PolicyName(string suffix)
    {
        var normalizedSuffix = ValidateSlug(suffix, nameof(suffix));
        var candidate = $"{Stem}-{normalizedSuffix}";
        return candidate.Length <= PolicyNameMaxLength
            ? candidate
            : candidate[..PolicyNameMaxLength].TrimEnd('-');
    }

    /// <summary>Derives a monthly consumption budget name.</summary>
    public string BudgetName(string suffix = "budget")
    {
        var normalizedSuffix = ValidateSlug(suffix, nameof(suffix));
        return $"{Stem}-{normalizedSuffix}";
    }

    private static string ValidateSlug(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        var trimmed = value.Trim();
        if (!SlugRegex().IsMatch(trimmed))
        {
            throw new ArgumentException(
                $"Value '{trimmed}' must contain only lowercase ASCII letters, digits, and hyphens ([a-z0-9-]).",
                paramName);
        }

        return trimmed;
    }

    private static string ComputeBase36Hash(string seed)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        var value = BinaryPrimitives.ReadUInt64BigEndian(hash) % Base36SixCharModulus;
        Span<char> chars = stackalloc char[6];
        for (var i = 5; i >= 0; i--)
        {
            chars[i] = Base36Alphabet[(int)(value % 36UL)];
            value /= 36UL;
        }

        return new string(chars);
    }

    private static string BuildKeyVaultName(string stem, string hash)
    {
        const string middle = "-kv-";
        var maxStemLength = KeyVaultMaxLength - middle.Length - hash.Length; // 24 - 4 - 6 = 14
        var candidateStem = stem.Length <= maxStemLength ? stem : stem[..maxStemLength];
        candidateStem = candidateStem.Trim('-');

        if (string.IsNullOrEmpty(candidateStem))
        {
            candidateStem = "v";
        }
        else if (!char.IsAsciiLetter(candidateStem[0]))
        {
            candidateStem = $"v{candidateStem}";
            if (candidateStem.Length > maxStemLength)
            {
                candidateStem = candidateStem[..maxStemLength].TrimEnd('-');
            }
        }

        var name = $"{candidateStem}{middle}{hash}";
        return name.Length <= KeyVaultMaxLength ? name : name[..KeyVaultMaxLength];
    }

    private static string BuildStorageAccountName(string stem, string hash)
    {
        const string marker = "st";
        var compact = CompactAlphanumeric(stem);
        var maxCompactLength = StorageAccountMaxLength - marker.Length - hash.Length; // 24 - 2 - 6 = 16
        if (compact.Length > maxCompactLength)
        {
            compact = compact[..maxCompactLength];
        }

        return $"{compact}{marker}{hash}";
    }

    private static string BuildContainerRegistryName(string stem, string hash)
    {
        const string prefix = "acr";
        var compact = CompactAlphanumeric(stem);
        var maxCompactLength = ContainerRegistryMaxLength - prefix.Length - hash.Length; // 50 - 3 - 6 = 41
        if (compact.Length > maxCompactLength)
        {
            compact = compact[..maxCompactLength];
        }

        return $"{prefix}{compact}{hash}";
    }

    private static string BuildAiFoundryAccountName(string stem, string hash)
    {
        const string middle = "-ai-";
        var maxStemLength = AiFoundryMaxLength - middle.Length - hash.Length; // 32 - 4 - 6 = 22
        var candidateStem = stem.Length <= maxStemLength ? stem : stem[..maxStemLength];
        candidateStem = candidateStem.Trim('-');
        if (string.IsNullOrEmpty(candidateStem))
        {
            candidateStem = "ai";
        }
        else if (!char.IsAsciiLetter(candidateStem[0]))
        {
            candidateStem = $"a{candidateStem}";
            if (candidateStem.Length > maxStemLength)
            {
                candidateStem = candidateStem[..maxStemLength].TrimEnd('-');
            }
        }

        var name = $"{candidateStem}{middle}{hash}";
        return name.Length <= AiFoundryMaxLength ? name : name[..AiFoundryMaxLength];
    }

    private static string CompactAlphanumeric(string value)
    {
        Span<char> buffer = stackalloc char[value.Length];
        var index = 0;
        foreach (var ch in value)
        {
            if (char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch))
            {
                buffer[index++] = ch;
            }
        }

        return new string(buffer[..index]);
    }

    [GeneratedRegex("^[a-z0-9-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();
}
