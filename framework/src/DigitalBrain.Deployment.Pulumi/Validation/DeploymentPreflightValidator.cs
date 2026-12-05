using System.Globalization;
using System.Text;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Inputs for <see cref="DeploymentPreflightValidator.Validate(PreflightValidationOptions)"/>.
/// </summary>
public sealed record PreflightValidationOptions
{
    /// <summary>Target environment name used in remediation commands (e.g. <c>test</c>, <c>prod</c>).</summary>
    public required string Environment { get; init; }

    /// <summary>Core deployment variable names required regardless of enabled integrations.</summary>
    public IReadOnlyList<string> CoreRequiredSettings { get; init; } = [];

    /// <summary>Core deployment secret names required regardless of enabled integrations.</summary>
    public IReadOnlyList<string> CoreRequiredSecrets { get; init; } = [];

    /// <summary>Enabled integration IDs to look up in <see cref="Registry"/>.</summary>
    public IReadOnlyList<string> EnabledIntegrations { get; init; } = [];

    /// <summary>Registry of declarative integration requirements.</summary>
    public IntegrationRegistry Registry { get; init; } = new();

    /// <summary>Environment variables and configuration settings available at preflight time.</summary>
    public IReadOnlyDictionary<string, string?> Variables { get; init; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Optional set of secret names already present in the target Azure Key Vault.</summary>
    public IReadOnlySet<string>? ExistingVaultSecretNames { get; init; }

    /// <summary>Optional GitHub repository (<c>owner/repo</c>) appended to remediation commands when provided.</summary>
    public string? GitHubRepository { get; init; }

    /// <summary>When <see langword="true"/>, unknown integration IDs in <see cref="EnabledIntegrations"/> are reported as missing requirements.</summary>
    public bool FailOnUnknownIntegration { get; init; } = true;
}

/// <summary>
/// Represents a single missing variable, secret, or unknown integration discovered during preflight validation.
/// </summary>
public sealed record PreflightMissingItem(
    string Kind,
    string Scope,
    string Name,
    string VaultSecretName,
    string Command);

/// <summary>
/// Outcome of <see cref="DeploymentPreflightValidator.Validate(PreflightValidationOptions)"/>,
/// including a deterministic Markdown table with exact <c>gh secret set</c> / <c>gh variable set</c> commands.
/// </summary>
public sealed record PreflightValidationResult(
    bool IsValid,
    IReadOnlyList<PreflightMissingItem> MissingItems,
    string MarkdownReport,
    string SummaryMessage,
    TimeSpan Elapsed);

/// <summary>
/// Fast, pure in-memory preflight validator for deployment settings, integration secrets, and existing Key Vault entries.
/// </summary>
public static class DeploymentPreflightValidator
{
    private const string SecretEnvPrefix = "KV_";

    /// <summary>
    /// Validates core deployment settings and enabled integration requirements against
    /// <see cref="PreflightValidationOptions.Variables"/> and <see cref="PreflightValidationOptions.ExistingVaultSecretNames"/>.
    /// </summary>
    public static PreflightValidationResult Validate(PreflightValidationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Environment);
        ArgumentNullException.ThrowIfNull(options.Registry);
        ArgumentNullException.ThrowIfNull(options.Variables);

        var startTimestamp = TimeProvider.System.GetTimestamp();
        var environment = options.Environment.Trim();
        var repoFlag = string.IsNullOrWhiteSpace(options.GitHubRepository)
            ? string.Empty
            : $" --repo {options.GitHubRepository.Trim()}";

        var variables = NormalizeDictionary(options.Variables);
        var vaultSecrets = NormalizeSet(options.ExistingVaultSecretNames);
        var missing = new List<PreflightMissingItem>();
        var seenMissing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var setting in options.CoreRequiredSettings)
        {
            CheckSetting(setting, "core", environment, repoFlag, variables, missing, seenMissing);
        }

        foreach (var secret in options.CoreRequiredSecrets)
        {
            CheckSecret(secret, "core", environment, repoFlag, variables, vaultSecrets, missing, seenMissing);
        }

        foreach (var rawId in options.EnabledIntegrations)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            var integrationId = rawId.Trim();
            if (!options.Registry.TryGet(integrationId, out var requirement) || requirement is null)
            {
                if (options.FailOnUnknownIntegration && seenMissing.Add($"Unknown:{integrationId}"))
                {
                    missing.Add(new PreflightMissingItem(
                        Kind: "Integration",
                        Scope: integrationId,
                        Name: integrationId,
                        VaultSecretName: string.Empty,
                        Command: $"# Register '{integrationId}' in IntegrationRegistry or disable it"));
                }

                continue;
            }

            foreach (var setting in requirement.RequiredSettings)
            {
                CheckSetting(setting, requirement.IntegrationId, environment, repoFlag, variables, missing, seenMissing);
            }

            foreach (var secret in requirement.RequiredSecrets)
            {
                CheckSecret(secret, requirement.IntegrationId, environment, repoFlag, variables, vaultSecrets, missing, seenMissing);
            }
        }

        var elapsed = TimeProvider.System.GetElapsedTime(startTimestamp);
        var isValid = missing.Count == 0;
        var markdown = BuildMarkdownReport(environment, isValid, missing);
        var summary = isValid
            ? $"Preflight validation passed for environment '{environment}' in {elapsed.TotalMilliseconds:F1}ms."
            : $"Preflight validation failed for environment '{environment}': {missing.Count} missing item(s).";

        return new PreflightValidationResult(isValid, missing, markdown, summary, elapsed);
    }

    /// <summary>
    /// Converts an environment secret name (e.g. <c>KV_GITHUB_PRIVATE_KEY_PEM</c>) or kebab-case name
    /// into its canonical Key Vault secret name (e.g. <c>github-private-key-pem</c>).
    /// </summary>
    public static string ToVaultSecretName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        if (trimmed.StartsWith(SecretEnvPrefix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[SecretEnvPrefix.Length..];
        }

        return trimmed.Replace('_', '-').ToLowerInvariant();
    }

    /// <summary>
    /// Converts a Key Vault secret name (e.g. <c>github-private-key-pem</c>) into its GitHub Environment secret name
    /// (<c>KV_GITHUB_PRIVATE_KEY_PEM</c>).
    /// </summary>
    public static string ToGitHubSecretName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        var upper = trimmed.Replace('-', '_').ToUpperInvariant();
        return upper.StartsWith(SecretEnvPrefix, StringComparison.Ordinal)
            ? upper
            : $"{SecretEnvPrefix}{upper}";
    }

    /// <summary>
    /// Converts a setting key into an uppercase GitHub Environment variable name.
    /// </summary>
    public static string ToGitHubVariableName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name.Trim()
            .Replace(":", "__", StringComparison.Ordinal)
            .Replace('-', '_')
            .ToUpperInvariant();
    }

    private static void CheckSetting(
        string settingName,
        string scope,
        string environment,
        string repoFlag,
        Dictionary<string, string?> variables,
        List<PreflightMissingItem> missing,
        HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(settingName))
        {
            return;
        }

        var trimmed = settingName.Trim();
        var ghVarName = ToGitHubVariableName(trimmed);
        if (HasNonEmptyValue(variables, trimmed) || HasNonEmptyValue(variables, ghVarName))
        {
            return;
        }

        if (seen.Add($"Variable:{ghVarName}"))
        {
            missing.Add(new PreflightMissingItem(
                Kind: "Variable",
                Scope: scope,
                Name: ghVarName,
                VaultSecretName: string.Empty,
                Command: $"gh variable set {ghVarName} --env {environment}{repoFlag}"));
        }
    }

    private static void CheckSecret(
        string secretName,
        string scope,
        string environment,
        string repoFlag,
        Dictionary<string, string?> variables,
        HashSet<string> vaultSecrets,
        List<PreflightMissingItem> missing,
        HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(secretName))
        {
            return;
        }

        var trimmed = secretName.Trim();
        var vaultName = ToVaultSecretName(trimmed);
        var ghSecretName = ToGitHubSecretName(trimmed);

        var presentInEnv = HasNonEmptyValue(variables, trimmed)
            || HasNonEmptyValue(variables, ghSecretName)
            || HasNonEmptyValue(variables, vaultName);

        var presentInVault = vaultSecrets.Contains(trimmed)
            || vaultSecrets.Contains(vaultName)
            || vaultSecrets.Contains(ghSecretName);

        if (presentInEnv || presentInVault)
        {
            return;
        }

        if (seen.Add($"Secret:{ghSecretName}"))
        {
            missing.Add(new PreflightMissingItem(
                Kind: "Secret",
                Scope: scope,
                Name: ghSecretName,
                VaultSecretName: vaultName,
                Command: $"gh secret set {ghSecretName} --env {environment}{repoFlag}"));
        }
    }

    private static bool HasNonEmptyValue(Dictionary<string, string?> variables, string key)
        => variables.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value);

    private static Dictionary<string, string?> NormalizeDictionary(IReadOnlyDictionary<string, string?> source)
    {
        var copy = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                copy[key.Trim()] = value;
            }
        }

        return copy;
    }

    private static HashSet<string> NormalizeSet(IReadOnlySet<string>? source)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return set;
        }

        foreach (var item in source)
        {
            if (!string.IsNullOrWhiteSpace(item))
            {
                set.Add(item.Trim());
            }
        }

        return set;
    }

    private static string BuildMarkdownReport(
        string environment,
        bool isValid,
        IReadOnlyList<PreflightMissingItem> missing)
    {
        if (isValid)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"Preflight validation passed for environment `{environment}`.");
        }

        var sb = new StringBuilder();
        sb.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"### Deployment Preflight Failed (`{environment}`)"));
        sb.AppendLine();
        sb.AppendLine("| Kind | Scope | Name | Remediation Command |");
        sb.AppendLine("| :--- | :--- | :--- | :--- |");
        foreach (var item in missing)
        {
            sb.Append("| ")
                .Append(item.Kind)
                .Append(" | ")
                .Append(item.Scope)
                .Append(" | `")
                .Append(item.Name)
                .Append("` | `")
                .Append(item.Command)
                .AppendLine("` |");
        }

        return sb.ToString();
    }
}
