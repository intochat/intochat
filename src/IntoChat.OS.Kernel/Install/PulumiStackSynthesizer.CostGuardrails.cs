using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntoChat.OS.Modules.Microsoft.Azure;

namespace IntoChat.OS.Kernel.Install;

public static partial class PulumiStackSynthesizer
{
    public const string PolicyDenyAcaSessionPoolsSuffix = "deny-aca-session-pools";
    public const string PolicyDenyAcaDedicatedAndScaleSuffix = "deny-aca-dedicated-and-runaway-scale";
    public const string PolicyDenyExpensiveComputeAndDbSkusSuffix = "deny-expensive-compute-and-db-skus";
    public const string CostBreakerRunbookName = "Stop-IntoChatCostBreaker";

    private const string ContributorRoleDefinitionId = "b24988ac-6180-42a0-ab88-20f7382dd24c";
    private const string DefaultExcludedRunbookArray = "@('LeedGenerator', 'leedgenerator', 'sv', 'NetworkWatcherRG')";

    public static string PolicyName(InstallConfig config, string suffix)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(suffix);
        var name = ResourceNames.For(config.Prefix, config.Env, suffix);
        return name.Length <= 64 ? name : name[..64].TrimEnd('-');
    }

    private static void AppendCostGuardrailPoliciesYaml(StringBuilder sb, InstallConfig c, CostGuardrailSpec spec)
    {
        var subscriptionScope = $"/subscriptions/{c.Subscription}";
        var notScopes = ResolveProtectedNotScopes(c.Subscription, spec.ProtectedResourceGroups);
        var notScopesBlock = BuildNotScopesYaml(notScopes);
        var policyTemplate = PulumiAssets.StripResourcesHeader(PulumiAssets.PolicyYamlTemplate);

        (string Suffix, string Json)[] definitions =
        [
            (PolicyDenyAcaSessionPoolsSuffix, PulumiAssets.PolicyDenyAcaSessionPoolsJson),
            (PolicyDenyAcaDedicatedAndScaleSuffix, PulumiAssets.PolicyDenyAcaDedicatedAndScaleJson),
            (PolicyDenyExpensiveComputeAndDbSkusSuffix, PulumiAssets.PolicyDenyExpensiveComputeAndDbSkusJson),
        ];

        foreach (var (suffix, json) in definitions)
        {
            var doc = JsonNode.Parse(json)?.AsObject()
                ?? throw new InvalidOperationException($"Declarative policy asset '{suffix}' is not a valid JSON object.");
            var policyName = PolicyName(c, suffix);
            var sanitized = SanitizeLogicalName(policyName);
            var defLogical = $"policy-def-{sanitized}";
            var assignLogical = $"policy-assign-{sanitized}";
            var displayName = (doc["displayName"]?.GetValue<string>() ?? policyName).Replace("{{env}}", c.Env, StringComparison.Ordinal);
            var description = doc["description"]?.GetValue<string>() ?? "";
            var assignmentDescription = doc["assignmentDescription"]?.GetValue<string>() ?? description;
            var mode = doc["mode"]?.GetValue<string>() ?? "All";
            var policyType = doc["policyType"]?.GetValue<string>() ?? "Custom";
            var excludeProtected = doc["excludeProtectedScopes"]?.GetValue<bool>() ?? false;
            var policyRuleNode = doc["policyRule"]
                ?? throw new InvalidOperationException($"Declarative policy asset '{suffix}' is missing 'policyRule'.");

            var ruleYaml = new StringBuilder();
            AppendJsonNodeAsYaml(ruleYaml, policyRuleNode, indent: 8);

            var rendered = policyTemplate
                .Replace("\"{{defLogical}}\":", $"{defLogical}:", StringComparison.Ordinal)
                .Replace("\"{{assignLogical}}\":", $"{assignLogical}:", StringComparison.Ordinal)
                .Replace("{{defLogical}}", defLogical, StringComparison.Ordinal)
                .Replace("{{policyName}}", policyName, StringComparison.Ordinal)
                .Replace("{{displayName}}", displayName, StringComparison.Ordinal)
                .Replace("{{description}}", description, StringComparison.Ordinal)
                .Replace("{{assignmentDescription}}", assignmentDescription, StringComparison.Ordinal)
                .Replace("\"{{mode}}\"", mode, StringComparison.Ordinal)
                .Replace("\"{{policyType}}\"", policyType, StringComparison.Ordinal)
                .Replace("{{subscriptionScope}}", subscriptionScope, StringComparison.Ordinal);

            rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{policyRule}}", ruleYaml.ToString());
            rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "      # {{notScopes}}", excludeProtected ? notScopesBlock : "");
            sb.Append(rendered);
        }
    }

    private static void AppendBudgetKillSwitchYaml(
        StringBuilder sb,
        InstallConfig c,
        DateTimeOffset now,
        BudgetKillSwitchSpec spec,
        string rgLogical,
        IReadOnlyDictionary<string, string> tags)
    {
        var intoChatRgScope = $"/subscriptions/{c.Subscription}/resourceGroups/{c.GroupName}";
        var aaName = string.IsNullOrWhiteSpace(spec.AutomationAccountName)
            ? ResourceNames.For(c.Prefix, c.Env, "cost-aa")
            : spec.AutomationAccountName;
        var runbookName = string.IsNullOrWhiteSpace(spec.RunbookName) ? CostBreakerRunbookName : spec.RunbookName;
        var actionGroupName = string.IsNullOrWhiteSpace(spec.ActionGroupName)
            ? ResourceNames.For(c.Prefix, c.Env, "cost-ag")
            : spec.ActionGroupName;
        var budgetName = string.IsNullOrWhiteSpace(spec.BudgetName)
            ? ResourceNames.For(c.Prefix, c.Env, "hard-cap-185eur")
            : spec.BudgetName;

        // The budget and the breaker webhook start at the month of synthesis (the caller's clock, so golden stacks stay fixed).
        var utcNow = now.ToUniversalTime();
        var currentMonthStartUtc = new DateTimeOffset(utcNow.Year, utcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var budgetStartDateUtc = currentMonthStartUtc.ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture);
        var budgetEndDateUtc = currentMonthStartUtc.AddYears(5).ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture);
        var webhookExpiryTimeUtc = currentMonthStartUtc.AddYears(4).ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture);

        var aaLogical = $"automation-account-{SanitizeLogicalName(aaName)}";
        var rbacLogical = $"role-grant-{SanitizeLogicalName(aaName)}-rg-contributor";
        var runbookLogical = $"automation-runbook-{SanitizeLogicalName(runbookName)}";
        var runbookPublishLogical = $"{runbookLogical}-publish";
        var webhookUriLogical = $"automation-webhook-{SanitizeLogicalName(aaName)}-uri";
        var webhookLogical = $"automation-webhook-{SanitizeLogicalName(aaName)}";
        var agLogical = $"action-group-{SanitizeLogicalName(actionGroupName)}";
        var budgetLogical = $"consumption-budget-{SanitizeLogicalName(budgetName)}";

        var rbacGuid = DeterministicGuid($"{intoChatRgScope}|{aaName}|{ContributorRoleDefinitionId}");
        var runbookScript = BuildCostBreakerRunbookScript(c.Subscription, c.GroupName, spec.ProtectedResourceGroups);
        var scriptHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(runbookScript)));
        var publishCommand = BuildRunbookPublishShellScript(c.Subscription, c.GroupName, aaName, runbookName, runbookScript);
        var generateWebhookUriCommand = BuildGenerateWebhookUriShellScript(c.Subscription, c.GroupName, aaName);
        var tagsBlock = BuildTagsYaml(tags, indent: 6);

        var rendered = PulumiAssets.StripResourcesHeader(PulumiAssets.BudgetKillSwitchYamlTemplate)
            .Replace("\"{{aaLogical}}\":", $"{aaLogical}:", StringComparison.Ordinal)
            .Replace("\"{{rbacLogical}}\":", $"{rbacLogical}:", StringComparison.Ordinal)
            .Replace("\"{{runbookLogical}}\":", $"{runbookLogical}:", StringComparison.Ordinal)
            .Replace("\"{{runbookPublishLogical}}\":", $"{runbookPublishLogical}:", StringComparison.Ordinal)
            .Replace("\"{{webhookUriLogical}}\":", $"{webhookUriLogical}:", StringComparison.Ordinal)
            .Replace("\"{{webhookLogical}}\":", $"{webhookLogical}:", StringComparison.Ordinal)
            .Replace("\"{{agLogical}}\":", $"{agLogical}:", StringComparison.Ordinal)
            .Replace("\"{{budgetLogical}}\":", $"{budgetLogical}:", StringComparison.Ordinal)
            .Replace("{{aaLogical}}", aaLogical, StringComparison.Ordinal)
            .Replace("{{runbookLogical}}", runbookLogical, StringComparison.Ordinal)
            .Replace("{{runbookPublishLogical}}", runbookPublishLogical, StringComparison.Ordinal)
            .Replace("{{webhookUriLogical}}", webhookUriLogical, StringComparison.Ordinal)
            .Replace("{{webhookLogical}}", webhookLogical, StringComparison.Ordinal)
            .Replace("{{agLogical}}", agLogical, StringComparison.Ordinal)
            .Replace("{{rgLogical}}", rgLogical, StringComparison.Ordinal)
            .Replace("{{aaName}}", aaName, StringComparison.Ordinal)
            .Replace("{{location}}", c.Location, StringComparison.Ordinal)
            .Replace("{{rbacGuid}}", rbacGuid, StringComparison.Ordinal)
            .Replace("{{intoChatRgScope}}", intoChatRgScope, StringComparison.Ordinal)
            .Replace("{{subscription}}", c.Subscription, StringComparison.Ordinal)
            .Replace("{{contributorRoleId}}", ContributorRoleDefinitionId, StringComparison.Ordinal)
            .Replace("{{runbookName}}", runbookName, StringComparison.Ordinal)
            .Replace("{{scriptHash}}", scriptHash, StringComparison.Ordinal)
            .Replace("{{webhookExpiryTimeUtc}}", webhookExpiryTimeUtc, StringComparison.Ordinal)
            .Replace("{{actionGroupName}}", actionGroupName, StringComparison.Ordinal)
            .Replace("\"{{alertEmailQuoted}}\"", YamlQuote(spec.AlertEmail), StringComparison.Ordinal)
            .Replace("{{budgetName}}", budgetName, StringComparison.Ordinal)
            .Replace("\"{{monthlyBudgetEur}}\"", spec.MonthlyBudgetEur.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{{budgetStartDateUtc}}", budgetStartDateUtc, StringComparison.Ordinal)
            .Replace("{{budgetEndDateUtc}}", budgetEndDateUtc, StringComparison.Ordinal);

        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{publishCommand}}", PulumiAssets.Indent(PulumiAssets.EscapePulumiYaml(publishCommand), 8));
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "        # {{generateWebhookUriCommand}}", PulumiAssets.Indent(PulumiAssets.EscapePulumiYaml(generateWebhookUriCommand), 8));
        rendered = PulumiAssets.ReplaceOptionalBlock(rendered, "      # {{tags}}", tagsBlock);
        sb.Append(rendered);
    }

    internal static string BuildCostBreakerRunbookScript(string subscriptionId, string targetResourceGroup, IReadOnlyList<string>? protectedResourceGroups)
    {
        var excluded = new List<string> { "LeedGenerator", "leedgenerator", "sv", "NetworkWatcherRG" };
        var seen = new HashSet<string>(excluded, StringComparer.Ordinal);
        if (protectedResourceGroups is not null)
        {
            foreach (var rg in protectedResourceGroups)
            {
                var trimmed = rg?.Trim();
                if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
                {
                    excluded.Add(trimmed);
                }
            }
        }
        var excludedLiteral = string.Join(", ", excluded.Select(rg => $"'{rg.Replace("'", "''", StringComparison.Ordinal)}'"));

        return PulumiAssets.CostBreakerRunbookScript
            .Replace("{{subscriptionId}}", subscriptionId, StringComparison.Ordinal)
            .Replace("{{targetResourceGroup}}", targetResourceGroup, StringComparison.Ordinal)
            .Replace(DefaultExcludedRunbookArray, $"@({excludedLiteral})", StringComparison.Ordinal);
    }

    private static string BuildRunbookPublishShellScript(
        string subscriptionId,
        string resourceGroup,
        string automationAccountName,
        string runbookName,
        string runbookScript)
    {
        var baseUri = $"https://management.azure.com/subscriptions/{subscriptionId}/resourceGroups/{resourceGroup}/providers/Microsoft.Automation/automationAccounts/{automationAccountName}/runbooks/{runbookName}";
        return $$"""
            set -eu
            _tmp="$(mktemp)"
            trap 'rm -f "$_tmp"' EXIT
            cat <<'INTOCHAT_RUNBOOK_EOF' > "$_tmp"
            {{runbookScript}}
            INTOCHAT_RUNBOOK_EOF
            az rest --method PUT --uri "{{baseUri}}/draft/content?api-version=2023-11-01" --headers "Content-Type=text/powershell" --body @"$_tmp" >/dev/null
            az rest --method POST --uri "{{baseUri}}/publish?api-version=2023-11-01" >/dev/null
            echo "Published runbook {{runbookName}}"
            """.ReplaceLineEndings("\n");
    }

    private static string BuildGenerateWebhookUriShellScript(
        string subscriptionId,
        string resourceGroup,
        string automationAccountName)
    {
        var uri = $"https://management.azure.com/subscriptions/{subscriptionId}/resourceGroups/{resourceGroup}/providers/Microsoft.Automation/automationAccounts/{automationAccountName}/webhooks/generateUri?api-version=2015-10-31";
        return $$"""
            set -eu
            az rest --method POST --uri "{{uri}}" --output tsv | tr -d '\r\n'
            """.ReplaceLineEndings("\n");
    }

    private static string BuildNotScopesYaml(IReadOnlyList<string> notScopes)
    {
        var sb = new StringBuilder();
        sb.Append("      notScopes:\n");
        foreach (var notScope in notScopes)
        {
            sb.Append("        - \"").Append(notScope).Append("\"\n");
        }
        return sb.ToString();
    }

    private static void AppendJsonNodeAsYaml(StringBuilder sb, JsonNode node, int indent)
    {
        var pad = new string(' ', indent);
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj)
                {
                    if (value is JsonObject or JsonArray)
                    {
                        sb.Append(pad).Append(key).Append(":\n");
                        AppendJsonNodeAsYaml(sb, value, indent + 2);
                    }
                    else
                    {
                        sb.Append(pad).Append(key).Append(": ").Append(FormatPolicyYamlScalar(value)).Append('\n');
                    }
                }
                break;

            case JsonArray arr:
                foreach (var item in arr)
                {
                    if (item is JsonObject itemObj)
                    {
                        var first = true;
                        foreach (var (key, value) in itemObj)
                        {
                            var prefix = first ? $"{pad}- " : $"{pad}  ";
                            first = false;
                            if (value is JsonObject or JsonArray)
                            {
                                sb.Append(prefix).Append(key).Append(":\n");
                                AppendJsonNodeAsYaml(sb, value, indent + 4);
                            }
                            else
                            {
                                sb.Append(prefix).Append(key).Append(": ").Append(FormatPolicyYamlScalar(value)).Append('\n');
                            }
                        }
                    }
                    else
                    {
                        sb.Append(pad).Append("- ").Append(FormatPolicyYamlScalar(item)).Append('\n');
                    }
                }
                break;
        }
    }

    private static string FormatPolicyYamlScalar(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return "null";
        }
        var element = value.GetValue<JsonElement>();
        if (element.ValueKind == JsonValueKind.String)
        {
            var str = element.GetString() ?? "";
            return str.Length > 0 && char.IsAsciiDigit(str[0]) ? YamlQuote(str) : str;
        }
        return element.GetRawText();
    }

    private static string[] ResolveProtectedNotScopes(string subscription, IReadOnlyList<string>? protectedResourceGroups)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var required in CostGuardrailConfig.DefaultProtectedResourceGroups)
        {
            if (seen.Add(required))
            {
                names.Add(required);
            }
        }
        if (protectedResourceGroups is not null)
        {
            foreach (var rg in protectedResourceGroups)
            {
                var trimmed = rg?.Trim();
                if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
                {
                    names.Add(trimmed);
                }
            }
        }

        return [.. names.Select(rg => $"/subscriptions/{subscription}/resourceGroups/{rg}")];
    }

    private static string SanitizeLogicalName(string raw)
        => new string([.. raw.ToLowerInvariant().Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '-')]).Trim('-');
}
