using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Deployment.Pulumi;

public sealed class DeploymentNaming
{
    private const string Base36Alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
    private const ulong Base36SixCharModulus = 2_176_782_336UL;
    private const int KeyVaultMaxLength = 24;
    private const int StorageAccountMaxLength = 24;
    private const int ContainerRegistryMaxLength = 50;
    private const int AiFoundryMaxLength = 32;
    private const int ContainerAppMaxLength = 32;
    private const int PolicyNameMaxLength = 64;
    private static readonly SearchValues<char> SlugChars = SearchValues.Create("0123456789abcdefghijklmnopqrstuvwxyz-");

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
        KeyVaultName = BuildPrefixedDashName(Stem, SubscriptionScopeHash, "-kv-", "v", KeyVaultMaxLength);
        StorageAccountName = BuildCompactName(Stem, SubscriptionScopeHash, "st", StorageAccountMaxLength);
        ContainerRegistryName = BuildCompactName(Stem, SubscriptionScopeHash, "acr", ContainerRegistryMaxLength, prefixFirst: true);
        AiFoundryAccountName = BuildPrefixedDashName(Stem, SubscriptionScopeHash, "-ai-", "a", AiFoundryMaxLength);
    }

    public string Prefix { get; }
    public string Environment { get; }
    public string Location { get; }
    public string SubscriptionId { get; }
    public string Stem { get; }
    public string SubscriptionScopeHash { get; }
    public string ResourceGroupName { get; }
    public string ContainerAppsEnvironmentName { get; }
    public string LogAnalyticsName { get; }
    public string KeyVaultName { get; }
    public string StorageAccountName { get; }
    public string ContainerRegistryName { get; }
    public string AiFoundryAccountName { get; }
    public string ResourceGroupScope => $"/subscriptions/{SubscriptionId}/resourceGroups/{ResourceGroupName}";
    public string SubscriptionScope => $"/subscriptions/{SubscriptionId}";

    public string ManagedIdentityName(string role) => $"{Stem}-{ValidateSlug(role, nameof(role))}-id";

    public string ContainerAppName(string role)
    {
        var normalizedRole = ValidateSlug(role, nameof(role));
        var candidate = $"{Stem}-{normalizedRole}";
        if (candidate.Length <= ContainerAppMaxLength) { return candidate; }
        var maxStemLen = ContainerAppMaxLength - normalizedRole.Length - 1;
        if (maxStemLen <= 0) { return candidate[..ContainerAppMaxLength].TrimEnd('-'); }
        var truncatedStem = Stem[..maxStemLen].TrimEnd('-');
        if (string.IsNullOrEmpty(truncatedStem))
        {
            return normalizedRole.Length <= ContainerAppMaxLength ? normalizedRole : normalizedRole[..ContainerAppMaxLength].TrimEnd('-');
        }
        return $"{truncatedStem}-{normalizedRole}";
    }

    public string PolicyName(string suffix)
    {
        var candidate = $"{Stem}-{ValidateSlug(suffix, nameof(suffix))}";
        return candidate.Length <= PolicyNameMaxLength ? candidate : candidate[..PolicyNameMaxLength].TrimEnd('-');
    }

    public string BudgetName(string suffix = "budget") => $"{Stem}-{ValidateSlug(suffix, nameof(suffix))}";

    private static string ValidateSlug(string value, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        var trimmed = value.Trim();
        if (trimmed.AsSpan().ContainsAnyExcept(SlugChars))
        {
            throw new ArgumentException($"Value '{trimmed}' must contain only lowercase ASCII letters, digits, and hyphens ([a-z0-9-]).", paramName);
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

    private static string BuildPrefixedDashName(string stem, string hash, string middle, string letterPrefix, int maxLength)
    {
        var maxStemLength = maxLength - middle.Length - hash.Length;
        var candidateStem = (stem.Length <= maxStemLength ? stem : stem[..maxStemLength]).Trim('-');
        if (string.IsNullOrEmpty(candidateStem)) { candidateStem = letterPrefix; }
        else if (!char.IsAsciiLetter(candidateStem[0]))
        {
            candidateStem = $"{letterPrefix}{candidateStem}";
            if (candidateStem.Length > maxStemLength) { candidateStem = candidateStem[..maxStemLength].TrimEnd('-'); }
        }
        var name = $"{candidateStem}{middle}{hash}";
        return name.Length <= maxLength ? name : name[..maxLength];
    }

    private static string BuildCompactName(string stem, string hash, string marker, int maxLength, bool prefixFirst = false)
    {
        var compact = CompactAlphanumeric(stem);
        var maxCompactLength = maxLength - marker.Length - hash.Length;
        if (compact.Length > maxCompactLength) { compact = compact[..maxCompactLength]; }
        return prefixFirst ? $"{marker}{compact}{hash}" : $"{compact}{marker}{hash}";
    }

    private static string CompactAlphanumeric(string value)
    {
        Span<char> buffer = stackalloc char[value.Length];
        var index = 0;
        foreach (var ch in value)
        {
            if (char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch)) { buffer[index++] = ch; }
        }
        return new string(buffer[..index]);
    }
}
