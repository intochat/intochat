using System.Globalization;
using System.Text;

namespace DigitalBrain.Deployment.Pulumi;

public static class DeploymentPreflightValidator
{
    private const string SecretEnvPrefix = "KV_";

    public static PreflightValidationResult Validate(PreflightValidationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Environment);
        ArgumentNullException.ThrowIfNull(options.Registry);
        ArgumentNullException.ThrowIfNull(options.Variables);

        var startTimestamp = TimeProvider.System.GetTimestamp();
        var environment = options.Environment.Trim();
        var repoFlag = string.IsNullOrWhiteSpace(options.GitHubRepository) ? string.Empty : $" --repo {options.GitHubRepository.Trim()}";
        var variables = NormalizeDictionary(options.Variables);
        var vaultSecrets = NormalizeSet(options.ExistingVaultSecretNames);
        var missing = new List<PreflightMissingItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var setting in options.CoreRequiredSettings) { CheckSetting(setting, "core", environment, repoFlag, variables, missing, seen); }
        foreach (var secret in options.CoreRequiredSecrets) { CheckSecret(secret, "core", environment, repoFlag, variables, vaultSecrets, missing, seen); }
        ValidateIntegrations(options, environment, repoFlag, variables, vaultSecrets, missing, seen);

        var elapsed = TimeProvider.System.GetElapsedTime(startTimestamp);
        var isValid = missing.Count == 0;
        var markdown = BuildMarkdownReport(environment, isValid, missing);
        var summary = isValid
            ? $"Preflight validation passed for environment '{environment}' in {elapsed.TotalMilliseconds:F1}ms."
            : $"Preflight validation failed for environment '{environment}': {missing.Count} missing item(s).";
        return new PreflightValidationResult(isValid, missing, markdown, summary, elapsed);
    }

    public static string ToVaultSecretName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        if (trimmed.StartsWith(SecretEnvPrefix, StringComparison.OrdinalIgnoreCase)) { trimmed = trimmed[SecretEnvPrefix.Length..]; }
        return trimmed.Replace('_', '-').ToLowerInvariant();
    }

    public static string ToGitHubSecretName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var upper = name.Trim().Replace('-', '_').ToUpperInvariant();
        return upper.StartsWith(SecretEnvPrefix, StringComparison.Ordinal) ? upper : $"{SecretEnvPrefix}{upper}";
    }

    public static string ToGitHubVariableName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name.Trim().Replace(":", "__", StringComparison.Ordinal).Replace('-', '_').ToUpperInvariant();
    }

    private static void ValidateIntegrations(PreflightValidationOptions options, string environment, string repoFlag, Dictionary<string, string?> variables, HashSet<string> vaultSecrets, List<PreflightMissingItem> missing, HashSet<string> seen)
    {
        foreach (var rawId in options.EnabledIntegrations)
        {
            if (string.IsNullOrWhiteSpace(rawId)) { continue; }
            var integrationId = rawId.Trim();
            if (!options.Registry.TryGet(integrationId, out var requirement) || requirement is null)
            {
                if (options.FailOnUnknownIntegration && seen.Add($"Unknown:{integrationId}"))
                {
                    missing.Add(new PreflightMissingItem("Integration", integrationId, integrationId, string.Empty, $"# Register '{integrationId}' in IntegrationRegistry or disable it"));
                }
                continue;
            }
            foreach (var setting in requirement.RequiredSettings) { CheckSetting(setting, requirement.IntegrationId, environment, repoFlag, variables, missing, seen); }
            foreach (var secret in requirement.RequiredSecrets) { CheckSecret(secret, requirement.IntegrationId, environment, repoFlag, variables, vaultSecrets, missing, seen); }
        }
    }

    private static void CheckSetting(string settingName, string scope, string environment, string repoFlag, Dictionary<string, string?> variables, List<PreflightMissingItem> missing, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(settingName)) { return; }
        var trimmed = settingName.Trim();
        var ghVarName = ToGitHubVariableName(trimmed);
        if (HasNonEmptyValue(variables, trimmed) || HasNonEmptyValue(variables, ghVarName)) { return; }
        if (seen.Add($"Variable:{ghVarName}"))
        {
            missing.Add(new PreflightMissingItem("Variable", scope, ghVarName, string.Empty, $"gh variable set {ghVarName} --env {environment}{repoFlag}"));
        }
    }

    private static void CheckSecret(string secretName, string scope, string environment, string repoFlag, Dictionary<string, string?> variables, HashSet<string> vaultSecrets, List<PreflightMissingItem> missing, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(secretName)) { return; }
        var trimmed = secretName.Trim();
        var vaultName = ToVaultSecretName(trimmed);
        var ghSecretName = ToGitHubSecretName(trimmed);
        var present = HasNonEmptyValue(variables, trimmed) || HasNonEmptyValue(variables, ghSecretName) || HasNonEmptyValue(variables, vaultName)
            || vaultSecrets.Contains(trimmed) || vaultSecrets.Contains(vaultName) || vaultSecrets.Contains(ghSecretName);
        if (present) { return; }
        if (seen.Add($"Secret:{ghSecretName}"))
        {
            missing.Add(new PreflightMissingItem("Secret", scope, ghSecretName, vaultName, $"gh secret set {ghSecretName} --env {environment}{repoFlag}"));
        }
    }

    private static bool HasNonEmptyValue(Dictionary<string, string?> variables, string key)
        => variables.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value);

    private static Dictionary<string, string?> NormalizeDictionary(IReadOnlyDictionary<string, string?> source)
    {
        var copy = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            if (!string.IsNullOrWhiteSpace(key)) { copy[key.Trim()] = value; }
        }
        return copy;
    }

    private static HashSet<string> NormalizeSet(IReadOnlySet<string>? source)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (source is null) { return set; }
        foreach (var item in source)
        {
            if (!string.IsNullOrWhiteSpace(item)) { set.Add(item.Trim()); }
        }
        return set;
    }

    private static string BuildMarkdownReport(string environment, bool isValid, IReadOnlyList<PreflightMissingItem> missing)
    {
        if (isValid) { return string.Create(CultureInfo.InvariantCulture, $"Preflight validation passed for environment `{environment}`."); }
        var sb = new StringBuilder();
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"### Deployment Preflight Failed (`{environment}`)"));
        sb.AppendLine();
        sb.AppendLine("| Kind | Scope | Name | Remediation Command |");
        sb.AppendLine("| :--- | :--- | :--- | :--- |");
        foreach (var item in missing)
        {
            sb.Append("| ").Append(item.Kind).Append(" | ").Append(item.Scope).Append(" | `").Append(item.Name).Append("` | `").Append(item.Command).AppendLine("` |");
        }
        return sb.ToString();
    }
}
