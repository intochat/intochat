using System.Reflection;
using System.Text;

namespace IntoChat.OS.Kernel.Install;

/// <summary>
/// Loads the declarative Pulumi YAML fragments (<c>deploy/command-*.yaml</c>, <c>deploy/templates/*.yaml</c>),
/// Azure Policy definitions (<c>deploy/policies/*.json</c>), CostBreaker runbook
/// (<c>deploy/runbooks/Stop-IntoChatCostBreaker.ps1</c>), and POSIX Azure CLI retry helper
/// (<c>scripts/az-retry.sh</c>) embedded into <c>IntoChat.OS.Kernel</c>.
/// </summary>
internal static class PulumiAssets
{
    private const string ResourcePrefix = "IntoChat.OS.Kernel.Install.Assets.";

    private static readonly Lazy<string> PulumiYamlField = new(() => LoadEmbedded("templates.stack.yaml"));
    private static readonly Lazy<string> StackConfigYamlField = new(() => LoadEmbedded("templates.stack-config.yaml"));
    private static readonly Lazy<string> CommandStopYamlField = new(() => LoadEmbedded("command-stop.yaml"));
    private static readonly Lazy<string> CommandStartYamlField = new(() => LoadEmbedded("command-start.yaml"));
    private static readonly Lazy<string> FoundationYamlField = new(() => LoadEmbedded("templates.foundation.yaml"));
    private static readonly Lazy<string> ContainerAppYamlField = new(() => LoadEmbedded("templates.container-app.yaml"));
    private static readonly Lazy<string> DevSlotJobYamlField = new(() => LoadEmbedded("templates.devslot-job.yaml"));
    private static readonly Lazy<string> PolicyYamlField = new(() => LoadEmbedded("templates.policy.yaml"));
    private static readonly Lazy<string> BudgetKillSwitchYamlField = new(() => LoadEmbedded("templates.budget-kill-switch.yaml"));
    private static readonly Lazy<string> PolicyDenyAcaSessionPoolsField = new(() => LoadEmbedded("policies.deny-aca-session-pools.json"));
    private static readonly Lazy<string> PolicyDenyAcaDedicatedAndScaleField = new(() => LoadEmbedded("policies.deny-aca-dedicated-and-runaway-scale.json"));
    private static readonly Lazy<string> PolicyDenyExpensiveComputeAndDbSkusField = new(() => LoadEmbedded("policies.deny-expensive-compute-and-db-skus.json"));
    private static readonly Lazy<string> CostBreakerRunbookField = new(() => LoadEmbedded("runbooks.Stop-IntoChatCostBreaker.ps1"));
    private static readonly Lazy<string> AzRetryScriptField = new(() => LoadEmbedded("az-retry.sh"));
    private static readonly Lazy<string> AzRetryFunctionField = new(() => ExtractMarkedBlock(AzRetryScriptField.Value, "az_retry"));
    private static readonly Lazy<string> StopRevisionsBodyField = new(() => ExtractMarkedBlock(AzRetryScriptField.Value, "stop_revisions_body"));
    private static readonly Lazy<string> StartRevisionBodyField = new(() => ExtractMarkedBlock(AzRetryScriptField.Value, "start_revision_body"));

    public static string PulumiYamlTemplate => PulumiYamlField.Value;

    public static string StackConfigYamlTemplate => StackConfigYamlField.Value;

    public static string CommandStopYamlTemplate => CommandStopYamlField.Value;

    public static string CommandStartYamlTemplate => CommandStartYamlField.Value;

    public static string FoundationYamlTemplate => FoundationYamlField.Value;

    public static string ContainerAppYamlTemplate => ContainerAppYamlField.Value;

    public static string DevSlotJobYamlTemplate => DevSlotJobYamlField.Value;

    public static string PolicyYamlTemplate => PolicyYamlField.Value;

    public static string BudgetKillSwitchYamlTemplate => BudgetKillSwitchYamlField.Value;

    public static string PolicyDenyAcaSessionPoolsJson => PolicyDenyAcaSessionPoolsField.Value;

    public static string PolicyDenyAcaDedicatedAndScaleJson => PolicyDenyAcaDedicatedAndScaleField.Value;

    public static string PolicyDenyExpensiveComputeAndDbSkusJson => PolicyDenyExpensiveComputeAndDbSkusField.Value;

    public static string CostBreakerRunbookScript => CostBreakerRunbookField.Value;

    public static string AzRetryScript => AzRetryScriptField.Value;

    public static string AzRetryFunction => AzRetryFunctionField.Value;

    public static string StopRevisionsBody => StopRevisionsBodyField.Value;

    public static string StartRevisionBody => StartRevisionBodyField.Value;

    /// <summary>
    /// Strips the leading <c>resources:\n</c> document wrapper from a standalone valid YAML resource template
    /// so its 2-space-indented resource entries can be composed directly under <c>resources:</c>.
    /// </summary>
    public static string StripResourcesHeader(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        const string prefix = "resources:\n";
        return yaml.StartsWith(prefix, StringComparison.Ordinal) ? yaml[prefix.Length..] : yaml;
    }

    /// <summary>
    /// Extracts a <c># BEGIN &lt;marker&gt;</c> .. <c># END &lt;marker&gt;</c> section from a YAML template
    /// while preserving its exact indentation.
    /// </summary>
    public static string ExtractYamlSection(string yaml, string marker)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentException.ThrowIfNullOrWhiteSpace(marker);

        var lines = yaml.ReplaceLineEndings("\n").Split('\n');
        var beginToken = $"# BEGIN {marker}";
        var endToken = $"# END {marker}";
        var startIndex = -1;
        var endIndex = -1;

        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (startIndex < 0 && string.Equals(trimmed, beginToken, StringComparison.Ordinal))
            {
                startIndex = i + 1;
                continue;
            }
            if (startIndex >= 0 && string.Equals(trimmed, endToken, StringComparison.Ordinal))
            {
                endIndex = i;
                break;
            }
        }

        if (startIndex < 0 || endIndex <= startIndex)
        {
            throw new InvalidOperationException($"Declarative YAML section marker '{marker}' was not found.");
        }

        return string.Join('\n', lines[startIndex..endIndex]) + "\n";
    }

    /// <summary>
    /// Replaces a full-line comment anchor (e.g. <c>"      # {{tags}}"</c>) with <paramref name="content"/>,
    /// or removes the anchor line cleanly when <paramref name="content"/> is empty.
    /// </summary>
    public static string ReplaceOptionalBlock(string template, string anchorLine, string content)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentException.ThrowIfNullOrEmpty(anchorLine);

        if (string.IsNullOrEmpty(content))
        {
            return template
                .Replace("\n" + anchorLine, string.Empty, StringComparison.Ordinal)
                .Replace(anchorLine + "\n", string.Empty, StringComparison.Ordinal);
        }

        return template.Replace(anchorLine, content.ReplaceLineEndings("\n").TrimEnd('\n'), StringComparison.Ordinal);
    }

    /// <summary>
    /// Escapes literal <c>${</c> sequences (such as POSIX shell parameter expansions) as <c>$${</c>
    /// so Pulumi YAML passes them through verbatim instead of resolving them as Pulumi expressions.
    /// </summary>
    public static string EscapePulumiYaml(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("${", "$${", StringComparison.Ordinal);
    }

    public static string Indent(string text, int spaces)
    {
        ArgumentNullException.ThrowIfNull(text);
        var pad = new string(' ', spaces);
        var lines = text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        var sb = new StringBuilder(text.Length + (lines.Length * spaces));
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }
            if (lines[i].Length > 0)
            {
                sb.Append(pad);
                sb.Append(lines[i]);
            }
        }
        return sb.ToString();
    }

    internal static string ExtractMarkedBlock(string script, string marker)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentException.ThrowIfNullOrWhiteSpace(marker);

        var lines = script.ReplaceLineEndings("\n").Split('\n');
        var beginToken = $"# BEGIN {marker}";
        var endToken = $"# END {marker}";
        var startIndex = -1;
        var endIndex = -1;

        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (startIndex < 0 && string.Equals(trimmed, beginToken, StringComparison.Ordinal))
            {
                startIndex = i + 1;
                continue;
            }
            if (startIndex >= 0 && string.Equals(trimmed, endToken, StringComparison.Ordinal))
            {
                endIndex = i;
                break;
            }
        }

        if (startIndex < 0 || endIndex <= startIndex)
        {
            throw new InvalidOperationException($"Declarative script marker '{marker}' was not found in embedded asset 'az-retry.sh'.");
        }

        var slice = lines[startIndex..endIndex];
        var minIndent = int.MaxValue;
        foreach (var line in slice)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            var indent = 0;
            while (indent < line.Length && line[indent] == ' ')
            {
                indent++;
            }
            if (indent < minIndent)
            {
                minIndent = indent;
            }
        }
        if (minIndent == int.MaxValue)
        {
            minIndent = 0;
        }

        var sb = new StringBuilder();
        for (var i = 0; i < slice.Length; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }
            var line = slice[i];
            sb.Append(line.Length >= minIndent ? line[minIndent..] : line);
        }
        return sb.ToString();
    }

    private static string LoadEmbedded(string fileName)
    {
        var assembly = typeof(PulumiAssets).Assembly;
        var resourceName = ResourcePrefix + fileName;
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded declarative IaC asset '{resourceName}' was not found in assembly '{assembly.GetName().Name}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}
